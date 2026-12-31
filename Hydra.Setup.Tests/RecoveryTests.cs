using Hydra.Setup.Services.Generation;
using Hydra.Setup.Services.Initialization;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Hydra.Setup.Tests;

public sealed class RecoveryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("hydra-recovery-");
    private readonly Checkpoint saved = new(Guid.NewGuid(), new("db-private", "frontend-private", "seed-private"),
        Guid.NewGuid(), 3, null);
    private InstallationJournal Journal() => new(root.FullName);

    private sealed class PausedWorker : IDatabaseWorker
    {
        internal readonly TaskCompletionSource<Guid> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<int> Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<int> ExecuteAsync(Guid id, ProductionFiles files, string password, Action<string> report)
        {
            report("Settings");
            report("ignored-private-output");
            Started.SetResult(id);
            return Finish.Task;
        }
    }

    [Fact]
    public async Task InterruptedAttemptResumesSameTargetOnceAndPersistsCompletion()
    {
        Journal().Save(saved);
        var worker = new PausedWorker();
        DatabaseInitialization Restart() => new(worker, Journal(), NullLogger<DatabaseInitialization>.Instance);
        var job = Restart();
        Assert.Equal("Interrupted",job.ResultKey);
        Assert.False(job.Retry(saved.Attempt, "short"));
        Assert.True(job.Retry(saved.Attempt, "test-only-password"));
        Assert.Equal(saved.Id, await worker.Started.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(job.Running);
        Assert.Equal(4, job.State!.Step);
        var competing = Restart();
        Assert.False(competing.Retry(job.State.Attempt,"another-password"));
        worker.Finish.SetResult(0);
        await job.Completion;
        var completed = Restart();
        Assert.True(completed.Completed);
        Assert.False(completed.Retry(completed.State!.Attempt, "another-password"));
        Assert.Equal(saved.Files,completed.State.Files);
        var raw = File.ReadAllText(Path.Combine(root.FullName,"current.protected"));
        Assert.DoesNotContain("db-private",raw);
        Assert.DoesNotContain("test-only-password",raw);
    }

    [Fact]
    public void DamagedCheckpointIsNeverTreatedAsANewInstallation()
    {
        Journal().Save(saved);
        var path = Path.Combine(root.FullName,"current.protected");
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 1;
        File.WriteAllBytes(path,bytes);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(()=>Journal().Read());
    }

    public void Dispose() => root.Delete(true);
}
