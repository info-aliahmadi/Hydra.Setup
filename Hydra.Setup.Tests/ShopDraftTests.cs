using Hydra.Setup.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Hydra.Setup.Tests;

public class ShopDraftTests
{
    private readonly Dictionary<string, StringValues> fields = new()
    {
        ["Name"] = "Example shop", ["Domain"] = "SHOP.example.com", ["Email"] = "shop@example.com",
        ["Language"] = "fa", ["Currency"] = "IRT", ["Zone"] = "Asia/Tehran"
    };

    [Theory]
    [InlineData("Name", "   ")]
    [InlineData("Domain", "https://example.com/path")]
    [InlineData("Email", "bad")]
    [InlineData("Language", "xx")]
    [InlineData("Currency", "XXX")]
    [InlineData("Zone", "unknown")]
    public async Task InvalidChangesKeepPreviousDraft(string key, string invalid)
    {
        var draft = new ShopDraft();
        Assert.True((await draft.SaveAsync(new FormCollection(fields))).Ready);
        Assert.Equal("shop.example.com", draft.Current.Domain);
        var previous = draft.Current;
        fields[key] = invalid;
        Assert.False((await draft.SaveAsync(new FormCollection(fields))).Ready);
        Assert.Same(previous, draft.Current);
    }

    [Fact]
    public async Task RejectsNonImageWithPngFilename()
    {
        using var content = new MemoryStream("not a logo"u8.ToArray());
        var files = new FormFileCollection { new FormFile(content, 0, content.Length, "Logo", "logo.png") };
        Assert.False((await new ShopDraft().SaveAsync(new FormCollection(fields, files))).Ready);
    }
}
