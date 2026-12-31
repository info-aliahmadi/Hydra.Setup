using Hydra.Setup.Services.Generation;

namespace Hydra.Setup.Services.Initialization;

internal sealed class DatabaseInitialization(IDatabaseWorker worker, InstallationJournal journal,
    ILogger<DatabaseInitialization> logger)
{
    internal static readonly string[] Steps =
        ["Prepared", "Connect", "Claim", "Migrate", "Settings", "Variants", "Administrator", "Verify"];

    private volatile Checkpoint? current = journal.Read();
    private volatile bool running;
    internal Task Completion { get; private set; } = Task.CompletedTask;
    internal Checkpoint? State => current;
    public string? ResultKey => current?.Result ?? (current != null && !running ? "Interrupted" : error);
    private string? error;
    public bool Completed => current?.Result == "Initialized";
    public bool Running => running;

    // Only release a rejected destination before migrations. Retain every claimed installation.
    internal bool CanCorrect => !running && current is { Step: <= 2, Result: "InvalidTarget" or "NotEmpty" or "Missing" or "Access" or "Unavailable" };

    internal bool Correct(Guid attempt)
    {
        using var lease = journal.TryAcquire();
        if (lease == null || !CanCorrect || current?.Attempt != attempt || journal.Read()?.Attempt != attempt) return false;
        journal.Clear();
        current = null;
        return true;
    }

    internal bool Start(string session, string revision, ConfigurationStage stage, ConfigurationReview review)
    {
        if (current != null || string.IsNullOrEmpty(revision) ||
            stage.Confirm(session, revision) is not { } package ||
            review.PasswordFor(session, package.Files) is not { } password)
        {
            error = "Stale";
            return false;
        }
        return Launch(new(package.Id, package.Files, Guid.Empty, 0, null), password);
    }

    internal bool Retry(Guid attempt, string password)
    {
        if (current is not { } saved || saved.Attempt != attempt || Completed || running ||
            string.IsNullOrWhiteSpace(password) || password.Length < 12) return false;
        return Launch(saved, password);
    }

    private bool Launch(Checkpoint requested, string password)
    {
        var lease = journal.TryAcquire();
        if (lease == null) return false;
        try
        {
            if (journal.Locked) { lease.Dispose(); return false; }
            var saved = journal.Read();
            if ((saved?.Attempt ?? Guid.Empty) != requested.Attempt || saved?.Result == "Initialized")
            {
                current = saved;
                lease.Dispose();
                return false;
            }
            // Resume against the same database marker. EF skips applied migrations and the worker
            // retries the entire seed transaction if its previous attempt did not commit.
            var attempt = requested with { Attempt = Guid.NewGuid(), Result = null, Step = 0 };
            journal.Save(attempt);
            running = true;
            current = attempt;
            error = null;
            // Only immutable inputs and singleton services outlive the HTTP request.
            Completion = Task.Run(() => RunAsync(attempt, password, lease));
            return true;
        }
        catch
        {
            lease.Dispose();
            error = "InitializeFailed";
            return false;
        }
    }

    private async Task RunAsync(Checkpoint attempt, string password, FileStream lease)
    {
        var result = "InitializeFailed";
        try
        {
            var code = await worker.ExecuteAsync(attempt.Id, attempt.Files, password, step =>
            {
                var index = Array.IndexOf(Steps, step);
                if (index <= attempt.Step) return;
                attempt = attempt with { Step = index };
                Publish(attempt);
            });
            result = code switch
            {
                0 => "Initialized", 10 => "InvalidTarget", 11 => "NotEmpty", 12 => "Busy",
                13 => "Missing", 14 => "Access", 15 => "Migration", 16 => "Owner",
                18 => "Unavailable", _ => "InitializeFailed"
            };
        }
        catch (Exception ex)
        {
            logger.LogError("Database initialization failed ({Category})", ex.GetType().Name);
        }
        finally
        {
            Publish(attempt with { Result = result });
            lease.Dispose();
            running = false;
        }
    }

    private void Publish(Checkpoint state)
    {
        current = state;
        // A failed progress write must not stop draining the child process's output.
        try { journal.Save(state); }
        catch (Exception ex) { logger.LogError("Checkpoint failed ({Category})", ex.GetType().Name); }
    }
}
