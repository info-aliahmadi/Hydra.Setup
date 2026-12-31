using Hydra.Setup.Services.Wallet;
using Xunit;

namespace Hydra.Setup.Tests;

public class WalletTests
{
    [Theory]
    [InlineData("IRT", "Zarinpal", true)]
    [InlineData("USD", "PayPal", false)]
    [InlineData("EUR", null, false)]
    public void DefaultsRespectShopAndProvider(string currency, string? provider, bool withdrawal)
    {
        var context = new WalletContext(currency, provider, false);
        var draft = WalletDraft.Defaults(context);
        Assert.Equal(withdrawal, draft.Withdrawal.Enabled);
        Assert.Equal(provider != null, draft.Purchase.Enabled);
        Assert.False(draft.Email);
        Assert.NotNull(draft.Configuration(context));
        Assert.NotNull(draft.Error(context with { Currency = "changed" }));
    }

    [Fact]
    public void ReviewRechecksDependencies()
    {
        var context = new WalletContext("USD", "PayPal", true);
        var draft = WalletDraft.Defaults(context) with { Saved = true, Months = "0" };
        var config = System.Text.Json.JsonSerializer.SerializeToElement(draft.Configuration(context));
        Assert.Equal("USD", config.GetProperty("Wallet").GetProperty("Currency").GetString());
        Assert.Equal("USD", config.GetProperty("GiftCard").GetProperty("Currency").GetString());
        Assert.Equal(0, config.GetProperty("GiftCard").GetProperty("ExpirationMonths").GetInt32());
        Assert.True(WalletDraft.Review(draft, context).Ready);
        Assert.False(WalletDraft.Review(draft, context with { Smtp = false }).Ready);
        Assert.False(WalletDraft.Review(draft, context with { Provider = null }).Ready);
        Assert.NotNull((draft with { Redeem = false }).Error(context));
    }

    [Theory]
    [InlineData("1,1")]
    [InlineData("1.5")]
    [InlineData("0")]
    [InlineData("101")]
    public void InvalidTomanPresetsAreRejected(string presets) =>
        Assert.Null(new AmountDraft(true, "1", "100", presets).Parse("IRT"));
}
