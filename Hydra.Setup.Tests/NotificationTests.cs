using System.Net;
using Hydra.Setup.Services.Notifications;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Hydra.Setup.Tests;

public class NotificationTests
{
    private static readonly NotificationDraft Draft = new(
        new(true, "smtp.example.com", "587", "StartTls", "user", "private-password", false, "shop@example.com", "Shop"),
        new(true, "imap.example.com", "993", "SslOnConnect", "", "", true),
        new(true, "AC" + new string('a', 32), new string('b', 32), "+14155550123"));

    [Fact]
    public void IndependentServicesAndSharedCredentials()
    {
        Assert.All(NotificationDraft.Channels, c => Assert.Null(Draft.Error(c)));
        var disabled = Draft with { Smtp = Draft.Smtp with { Enabled = false } };
        Assert.NotNull(disabled.Error("imap"));
        var separate = disabled with { Imap = disabled.Imap with { Shared = false, Username = "user", Password = "password" } };
        Assert.Null(separate.Error("imap"));
        Assert.NotNull((Draft with { Smtp = Draft.Smtp with { Security = "None" } }).Error("smtp"));
        Assert.NotNull((Draft with { Sms = Draft.Sms with { From = "123" } }).Error("sms"));
        Assert.False(NotificationDraft.Email("test@example.com\r\nBcc: other@example.com"));
    }

    [Fact]
    public void EncryptedDraftInvalidatesSharedLoginsAndKeepsSecretsOffReview()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new NotificationStore(cache, new EphemeralDataProtectionProvider());
        foreach (var key in new[] { "draft", "saved", "smtp", "imap", "sms" }) store.Put("session", Draft, key);
        Assert.DoesNotContain(Draft.Smtp.Password, cache.Get<string>("notifications.draft")!);
        var review = store.Review("session");
        Assert.True(review.Ready);
        Assert.All(review.Rows, row => {
            Assert.Contains("Verified", row.Value);
            Assert.DoesNotContain(Draft.Smtp.Password, row.Value);
            Assert.DoesNotContain(Draft.Sms.Token, row.Value);
        });
        var edited = Draft with { Smtp = Draft.Smtp with { Password = "changed" } };
        store.Put("session", edited);
        Assert.False(store.Review("session").Ready);
        Assert.False(store.Verified("session", edited, "smtp"));
        Assert.False(store.Verified("session", edited, "imap"));
        Assert.True(store.Verified("session", edited, "sms"));
    }

    [Fact]
    public async Task TwilioTestNeverSendsAndSendUsesOnlyTheRequestedNumber()
    {
        var fake = new TwilioHandler();
        using var client = new HttpClient(fake);
        var service = new TwilioProbe(client);
        Assert.True((await service.RunAsync(Draft.Sms, null, default)).Ready);
        Assert.Equal(0, fake.Sends);
        Assert.True((await service.RunAsync(Draft.Sms, "+14155550124", default)).Ready);
        Assert.Equal(1, fake.Sends);
        var cooldown = new SendCooldown();
        Assert.True(cooldown.TryStart("sms"));
        Assert.False(cooldown.TryStart("sms"));
        Assert.True(cooldown.TryStart("smtp"));
        Assert.True(cooldown.TryStart("smtp", false));
        Assert.False(cooldown.TryStart("smtp", false));
        Assert.NotEqual("ProbeImap", NotificationEndpoints.Message("ProbeImap", "en"));
        Assert.NotEqual(NotificationEndpoints.Message("ProbeSms", "fa-IR"), NotificationEndpoints.Message("ProbeSms", "ar"));
    }

    private sealed class TwilioHandler : HttpMessageHandler
    {
        public int Sends { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("api.twilio.com", request.RequestUri!.Host);
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            if (request.Method == HttpMethod.Get)
            {
                Assert.Null(request.Content);
                Assert.DoesNotContain("Messages", request.RequestUri.AbsolutePath);
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"status":"active"}""") };
            }
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.EndsWith("/Messages.json", request.RequestUri.AbsolutePath);
            Assert.Contains("To=%2B14155550124", await request.Content!.ReadAsStringAsync(token));
            Sends++;
            return new(HttpStatusCode.Created) { Content = new StringContent("""{"status":"queued"}""") };
        }
    }
}
