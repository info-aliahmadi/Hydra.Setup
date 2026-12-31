using Hydra.Setup.Services.Initialization;
using Microsoft.Extensions.Logging.Abstractions;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hydra.Setup.Services;
using Hydra.Setup.Services.Generation;
using Hydra.Setup.Services.Notifications;
using Hydra.Setup.Services.Payments;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using Npgsql;
using Xunit;

namespace Hydra.Setup.Tests;

public class GenerationTests
{
    private sealed class RecordingWorker : IDatabaseWorker
    {
        public int Calls { get; private set; }
        public Task<int> ExecuteAsync(Guid installationId, ProductionFiles files, string password, Action<string> report)
        {
            Assert.NotEqual(Guid.Empty, installationId);
            Assert.Equal("owner-secret", password);
            Assert.DoesNotContain(password, files.Seed);
            report("Migrate");
            return Task.FromResult(++Calls == 1 ? 15 : 0);
        }
    }

    private static InstallationInputs Example() => new(
        new("db.example.org", "5432", "shop", "owner", "secret;Database=wrong", true),
        new("Example", "shop.example.org", "shop@example.org", "en", "USD", "UTC"),
        new("custom", true, []), new("Owner", "owner@example.org", ""), null, null, null, null);

    [Fact]
    public void SkippedFeaturesAreInactiveAndConnectionValuesAreEscaped()
    {
        var keys = SigningKeys.Create();
        var result = ProductionConfiguration.Render(Example(), keys);
        var config = JsonNode.Parse(result.Backend)!;
        var db = new NpgsqlConnectionStringBuilder(config["ConnectionStrings"]!["DefaultConnection"]!.GetValue<string>());
        Assert.Equal("shop", db.Database);
        Assert.Equal("secret;Database=wrong", db.Password);
        Assert.Equal(SslMode.VerifyFull, db.SslMode);
        Assert.False(config["Wallet"]!["Enabled"]!.GetValue<bool>());
        Assert.False(config["GiftCard"]!["Enabled"]!.GetValue<bool>());
        Assert.False(config["NotificationSetting"]!["SmtpSetting"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("", config["Authentication"]!["Payment"]!["Provider"]!.GetValue<string>());
        Assert.Contains("shop.example.org;localhost;127.0.0.1", result.Backend);
        Assert.Contains("HYDRA_VAPID_PUBLIC_KEY=", result.Frontend);
        Assert.DoesNotContain("NEXT_PUBLIC_", result.Frontend);
        Assert.True(config["Installation"]!["Managed"]!.GetValue<bool>());
        Assert.Contains("NEXTAUTH_URL=https://shop.example.org/internal/auth\n", result.Frontend);
        Assert.Contains("HYDRA_PUBLIC_ORIGIN=https://shop.example.org\n", result.Frontend);
        Assert.DoesNotContain(keys.Bearer, result.Frontend);
        Assert.DoesNotContain(keys.PrivatePush, result.Frontend);
        Assert.DoesNotContain("secret;", result.Frontend + result.Seed);
        Assert.DoesNotContain("Password", result.Seed);
        Assert.NotEqual(keys.NextAuth, SigningKeys.Create().NextAuth);
    }

    [Fact]
    public void IncludesOnlySelectedProviderAndResolvesSharedMailCredentials()
    {
        var mail = new NotificationDraft(
            new(true, "mail.example.org", "587", "StartTls", "user", "mail-secret", false, "owner@example.org", "Owner"),
            new(true, "mail.example.org", "993", "SslOnConnect", "", "", true),
            new(false, "", "unused-token", ""));
        var payment = new PaymentDraft("Online", "PayPal", "Live", "client", "paypal-secret", "unused-id", "", true);
        var input = Example() with { Notifications = mail, Payment = payment };
        var files = ProductionConfiguration.Render(input, SigningKeys.Create());
        var root = JsonNode.Parse(files.Backend)!;
        Assert.Equal("mail-secret", root["NotificationSetting"]!["ImapSetting"]!["Password"]!.GetValue<string>());
        Assert.Contains("paypal-secret", files.Backend);
        Assert.DoesNotContain("unused-", files.Backend);
        Assert.DoesNotContain("paypal-secret", files.Seed + files.Frontend);
        Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Render(input with
            { Shop = input.Shop with { Currency = "IRT" } }, SigningKeys.Create()));
    }

    [Fact]
    public async Task GenerationRequiresMatchingDraftsAndPreservesKeysForRetries()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var protection = new EphemeralDataProtectionProvider();
        var shop = new ShopDraft();
        var review = new ConfigurationReview(cache, protection, shop);
        var stage = new ConfigurationStage(cache, protection, review, new SystemChecks());
        const string session = "test";
        Assert.False(stage.Generate(session));
        Assert.True((await shop.SaveAsync(new FormCollection(new Dictionary<string, StringValues>
        {
            ["Name"]="Example", ["Domain"]="shop.example.org", ["Email"]="shop@example.org",
            ["Language"]="fa", ["Currency"]="IRT", ["Zone"]="UTC"
        }))).Ready);
        review.RecordProbe(session, new FormCollection(new Dictionary<string, StringValues>
        {
            ["Host"]="localhost", ["Port"]="5432", ["DatabaseName"]="shop", ["Username"]="owner", ["Password"]="db-secret"
        }), new("Database", "OK", true));
        void Save(string key, object data) => cache.Set(key, protection.CreateProtector("WizardDraft",session,key)
            .Protect(JsonSerializer.Serialize(data)));
        Save("variants", new VariantDraft("custom", true, []));
        Save("administrator", new { Name="Owner", Email="owner@example.org", Phone="", Password="owner-secret" });
        cache.Set("administrator.saved",cache.Get<string>("administrator"));
        foreach (var step in new[]{"requirements","payment","wallet","notifications","shipping"})
            review.SetSkipped(session,step,true);
        Assert.True(stage.Generate(session));
        var revision = stage.Revision(session);
        var first = stage.Current(session)!;
        Assert.DoesNotContain("owner-secret",first.Backend + first.Seed + first.Frontend);
        Assert.DoesNotContain("secret",JsonSerializer.Serialize(stage.Preview(session)));
        Assert.Null(stage.Current("other"));
        Assert.True(stage.Generate(session));
        Assert.Equal(first,stage.Current(session));
        Save("variants",new VariantDraft("different",true,[]));
        Assert.Null(stage.Current(session));
        Assert.True(stage.Generate(session));
        Assert.Equal(first.Frontend,stage.Current(session)!.Frontend);
        var worker = new RecordingWorker();
        var path = Directory.CreateTempSubdirectory("hydra-checkpoint-");
        try
        {
            DatabaseInitialization Create() => new(worker, new InstallationJournal(path.FullName),
                NullLogger<DatabaseInitialization>.Instance);
            var init = Create();
            Assert.False(init.Start(session,revision,stage,review));
            Assert.Equal("Stale",init.ResultKey);
            Assert.Equal(0,worker.Calls);
            Assert.True(init.Start(session,stage.Revision(session),stage,review));
            await init.Completion;
            Assert.Equal("Migration",init.ResultKey);
            var resumed = Create();
            Assert.Equal("Migration",resumed.ResultKey);
            Assert.Equal(3,resumed.State!.Step);
            Assert.False(resumed.Retry(Guid.NewGuid(),"owner-secret"));
            Assert.True(resumed.Retry(resumed.State.Attempt,"owner-secret"));
            await resumed.Completion;
            Assert.True(resumed.Completed);
            Assert.True(Create().Completed);
            Assert.False(resumed.Start(session,stage.Revision(session),stage,review));
            Assert.Equal(2,worker.Calls);
        }
        finally { path.Delete(true); }
        review.SetSkipped(session,"wallet",false);
        Assert.False(stage.Generate(session));
        Assert.Null(stage.Current(session));
    }

    [Theory]
    [InlineData("fa","ایجاد پیکربندی")]
    [InlineData("ar","إنشاء الإعدادات")]
    [InlineData("en","Generate configuration")]
    public void ReviewResourcesAreAvailable(string language, string expected)
    {
        var manager = new System.Resources.ResourceManager("Hydra.Setup.Resources.Generation",typeof(ShopDraft).Assembly);
        Assert.NotEmpty(manager.GetString("Initialized",CultureInfo.GetCultureInfo(language))!);
        Assert.Equal(expected,manager.GetString("Generate", CultureInfo.GetCultureInfo(language)));
    }
}
