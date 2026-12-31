using Hydra.Setup.Services;
using Xunit;

namespace Hydra.Setup.Tests;

public class VariantDraftTests
{
    [Fact]
    public void ValidateCustomOptions()
    {
        var option = new OptionType("ring_size", "Ring size", 0, true, true, true, 1, ["6", "7"]);
        var draft = new VariantDraft("Custom", true, [option]);
        Assert.True(draft.IsValid());
        var swatch = option with { DisplayType = 3, Colors = new() { ["6"] = "#AA1122" } };
        Assert.True((draft with { Types = [swatch] }).IsValid());
        swatch.Colors!["6"] = "invalid";
        Assert.False((draft with { Types = [swatch] }).IsValid());
        Assert.False((draft with { Types = [option, option] }).IsValid());
        Assert.False((draft with { Types = [option with { DisplayType = 5 }] }).IsValid());
        Assert.False((draft with { Types = [option with { Values = ["Gold", "gold"] }] }).IsValid());
    }
}
