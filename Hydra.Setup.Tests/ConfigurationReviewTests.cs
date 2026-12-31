using System.Text.Json;
using Hydra.Setup.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Hydra.Setup.Tests;

public class ConfigurationReviewTests
{
    [Fact]
    public void SkipIsReversibleAndOnlyAvailableForOptionalSteps()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var review = new ConfigurationReview(cache, new EphemeralDataProtectionProvider(), new ShopDraft());
        foreach (var step in new[] { "database", "shop", "variants", "administrator" })
            Assert.Throws<ArgumentException>(() => review.SetSkipped("session", step, true));
        foreach (var step in new[] { "shipping", "notifications", "payment", "wallet" })
        {
            review.SetSkipped("session", step, true);
            Assert.True(review.Build("session").Single(item => item.Path == step).Ready);
            Assert.False(review.Skipped("other", step));
            review.SetSkipped("session", step, false);
            Assert.False(review.Build("session").Single(item => item.Path == step).Ready);
        }
    }

    [Fact]
    public void ShippingUsesTheShopSelectionBeforeExplicitSave()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var keys = new EphemeralDataProtectionProvider();
        var review = new ConfigurationReview(cache, keys, new ShopDraft());
        Assert.Equal("IRT", review.ShopCurrency("session"));
        var shop = keys.CreateProtector("WizardDraft", "session", "shop");
        cache.Set("shop", shop.Protect(JsonSerializer.Serialize(new { Currency = "EUR" })));
        Assert.Equal("EUR", review.ShopCurrency("session"));
        var shipping = keys.CreateProtector("WizardDraft", "session", "shipping");
        var rate = Hydra.Setup.Services.Shipping.ShippingDraft.Defaults("EUR") with { Saved = true };
        cache.Set("shipping", shipping.Protect(JsonSerializer.Serialize(rate)));
        Assert.True(review.Build("session").Single(x => x.Path == "shipping").Ready);
        cache.Set("shop", shop.Protect(JsonSerializer.Serialize(new { Currency = "USD" })));
        Assert.False(review.Build("session").Single(x => x.Path == "shipping").Ready);
    }

    [Fact]
    public void ReviewRequiresMatchingProbeAndNeverIncludesCredentials()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var keys = new EphemeralDataProtectionProvider();
        var review = new ConfigurationReview(cache, keys, new ShopDraft());
        Assert.All(review.Build("session"), part => Assert.False(part.Ready));
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["Host"] = "localhost", ["Port"] = "5432", ["DatabaseName"] = "shop",
            ["Username"] = "owner", ["Password"] = "private-test-value"
        });
        review.RecordProbe("session", form, new Check("Database", "Connected", true));
        var db = review.Build("session")[0];
        Assert.True(db.Ready);
        Assert.DoesNotContain(db.Rows, row => row.Value == "private-test-value");

        var protector = keys.CreateProtector("WizardDraft", "session", "database");
        var edit = JsonSerializer.Serialize(new { Host = "localhost", Port = "5432", DatabaseName = "shop",
            Username = "owner", Password = "different", CreateIfMissing = false });
        cache.Set("database", protector.Protect(edit));
        Assert.False(review.Build("session")[0].Ready);
    }

    [Fact]
    public void ChangedAdministratorRequiresSavingAgain()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var keys = new EphemeralDataProtectionProvider();
        var review = new ConfigurationReview(cache, keys, new ShopDraft());
        var protector = keys.CreateProtector("WizardDraft", "session", "administrator");
        var data = new { Name = "Owner", Email = "owner@example.com", Phone = "", Password = "private-test-value" };
        var encrypted = protector.Protect(JsonSerializer.Serialize(data));
        cache.Set("administrator.saved", encrypted);
        cache.Set("administrator", encrypted);
        Assert.True(review.Build("session").Single(section => section.Path == "administrator").Ready);
        cache.Set("administrator", protector.Protect(JsonSerializer.Serialize(data with { Name = "Edited" })));
        Assert.False(review.Build("session").Single(section => section.Path == "administrator").Ready);
    }
}
