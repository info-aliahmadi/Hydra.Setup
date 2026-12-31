using Hydra.Setup.Services.Shipping;
using Xunit;

namespace Hydra.Setup.Tests;

public class ShippingTests
{
    [Fact]
    public void TomanDefaultsMatchExistingStores()
    {
        var draft = ShippingDraft.Defaults("IRT");
        var settings = draft.Configuration("IRT");
        Assert.Equal("Ground", settings.Method);
        Assert.Equal(100000m, settings.Cost);
        Assert.Equal(2000000m, settings.FreeShippingThreshold);
        Assert.False(ShippingDraft.Review(draft, "IRT").Ready);
        Assert.True(ShippingDraft.Review(draft with { Saved = true }, "IRT").Ready);
        Assert.False(ShippingDraft.Review(draft with { Saved = true }, "EUR").Ready);
    }

    [Theory]
    [InlineData("IRT", "1.25")]
    [InlineData("EUR", "1.234")]
    [InlineData("USD", "-4")]
    [InlineData("USD", "0")]
    [InlineData("USD", "")]
    [InlineData("USD", "abc")]
    public void RejectsInvalidAmounts(string currency, string value)
    {
        var draft = ShippingDraft.Defaults(currency) with { Policy = "FixedRate", Cost = value };
        Assert.NotNull(draft.Error(currency));
        Assert.NotNull((draft with { Cost = "1", ThresholdEnabled = true, Threshold = value }).Error(currency));
    }

    [Fact]
    public void InactiveFieldsCannotChangeTheSavedPolicy()
    {
        var draft = new ShippingDraft("USD", "FixedRate", "5.75", false, "20", "PayOnDelivery", true);
        var rate = draft.Configuration("USD");
        Assert.Equal(5.75m, rate.Cost);
        Assert.Null(rate.FreeShippingThreshold);
        Assert.Equal("PayOnDelivery", rate.PaymentMode);
        var free = (draft with { Policy = "Free" }).Configuration("USD");
        Assert.Equal(0m, free.Cost);
        Assert.Null(free.FreeShippingThreshold);
        Assert.Equal("CustomerChoice", free.PaymentMode);
        Assert.NotNull((draft with { PaymentMode = "Other" }).Error("USD"));
    }
}
