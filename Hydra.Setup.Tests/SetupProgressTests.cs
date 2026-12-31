using Hydra.Setup.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Hydra.Setup.Tests;

public class SetupProgressTests
{
    [Theory]
    [InlineData(8, 0)]
    [InlineData(12, 9)]
    [InlineData(25, 24)]
    public async Task ProgressIsDerivedFromTheStepList(int count, int index)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var steps = Enumerable.Range(1, count).Select(i => new SetupStep("/step" + i, "Stage " + i)).ToArray();
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var args = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(SetupProgress.Steps)] = steps, [nameof(SetupProgress.Index)] = index
            });
            return (await renderer.RenderComponentAsync<SetupProgress>(args)).ToHtmlString();
        });
        Assert.Contains($"Step {index + 1} of {count}", html);
        Assert.Contains($"<strong>Stage {index + 1}</strong>", html);
        Assert.Contains($"value=\"{index + 1}\" max=\"{count}\"", html);
        Assert.Contains("aria-current=\"step\"", html);
        Assert.Contains($"Stage {count}</li>", html);
    }
}
