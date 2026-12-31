using System.Net;
using Hydra.Setup.Services;
using Hydra.Setup.Services.Completion;
using Hydra.Setup.Services.Initialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Hydra.Setup.Tests;

public sealed class CompletionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("hydra-completion-");
    private readonly SetupAccess access = new(TimeProvider.System);
    private readonly Guid id = Guid.NewGuid();
    private readonly Guid attempt = Guid.NewGuid();
    private readonly Probe probe = new();
    private InstallationJournal Journal() => new(root.FullName);
    private Checkpoint State(string result) => new(id,new(
        """{"CoreOrigin":{"Url":"https://example.org"},"WebPush":{"PublicKey":"public-test-key"}}""",
        "private-environment","private-seed"),attempt,7,result);

    private sealed class Probe : HttpMessageHandler
    {
        public string? FailedPath { get; set; }
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            var uri = request.RequestUri!;
            Assert.Equal("127.0.0.1",uri.Host);
            if (uri.AbsolutePath == FailedPath)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found));
            if (uri.AbsolutePath == "/internal/ready")
            {
                Assert.True(request.Headers.Contains(uri.Port == 5000 ? "X-Hydra-Installation" : "X-Hydra-Push-Key"));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html/>",System.Text.Encoding.UTF8,"text/html")
            });
        }
    }

    private InstallationCompletion Service() => new(Journal(),access,
        new DeploymentChecks(new HttpClient(probe),new ConfigurationBuilder().Build()),
        NullLogger<InstallationCompletion>.Instance);

    [Fact]
    public async Task OnlyCompletedMatchingAttemptCanLockAndReceiptIsSingleUse()
    {
        var session = access.Redeem(access.Issue());
        var service = Service();
        Journal().Save(State("Interrupted"));
        Assert.Null(await service.FinishAsync(attempt,default));
        Journal().Save(State("Initialized"));
        Assert.Null(await service.FinishAsync(Guid.NewGuid(),default));
        Assert.Equal(0,probe.Calls);
        using (Journal().TryAcquire()) Assert.Null(await service.FinishAsync(attempt,default));
        var ticket = await service.FinishAsync(attempt,default);
        Assert.NotNull(ticket);
        Assert.False(access.Allows(session));
        Assert.Null(service.Redeem("wrong"));
        Assert.Equal("https://example.org",service.Redeem(ticket));
        Assert.Null(service.Redeem(ticket));
        Assert.True(Journal().Locked);
        Assert.Null(Journal().Read());
        Assert.False(File.Exists(Path.Combine(root.FullName,"current.protected")));
        Assert.DoesNotContain("private",File.ReadAllText(Path.Combine(root.FullName,"installed.json")));
        Assert.Throws<InvalidOperationException>(()=>Journal().Save(State("Initialized")));
        Assert.Null(await Service().FinishAsync(attempt,default));
    }

    [Theory]
    [InlineData("/internal/ready")]
    [InlineData("/login")]
    [InlineData("/")]
    public async Task RedirectsAndFailedChecksKeepRecoveryAvailable(string path)
    {
        var session = access.Redeem(access.Issue());
        probe.FailedPath = path;
        Journal().Save(State("Initialized"));
        Assert.Null(await Service().FinishAsync(attempt,default));
        Assert.True(access.Allows(session));
        Assert.False(Journal().Locked);
        Assert.NotNull(Journal().Read());
    }

    public void Dispose() => root.Delete(true);
}
