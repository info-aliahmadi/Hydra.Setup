using System.Security.Cryptography;
using Hydra.Setup.Components;
using Hydra.Setup.Services.Initialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Hydra.Setup.Services.Completion;

internal sealed class InstallationCompletion(InstallationJournal journal, SetupAccess access,
    DeploymentChecks checks, ILogger<InstallationCompletion> logger)
{
    private sealed record Receipt(string Token, string Origin);
    private Receipt? receipt;

    internal async Task<string?> FinishAsync(Guid attempt, CancellationToken token)
    {
        using var lease = journal.TryAcquire();
        if (lease == null || journal.Locked || journal.Read() is not { Result: "Initialized" } state ||
            state.Attempt != attempt) return null;

        // A successful page preview is never authorization to skip a fresh readiness check.
        var report = await checks.RunAsync(state, token);
        if (!report.Ready) return null;
        token.ThrowIfCancellationRequested();
        var ticket = new Receipt(RandomNumberGenerator.GetHexString(64), report.Origin);
        journal.Seal(state.Id);
        access.Revoke();
        Interlocked.Exchange(ref receipt, ticket);
        try { journal.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Setup locked. Could not remove the protected recovery checkpoint.");
        }
        return ticket.Token;
    }

    internal string? Redeem(string? token)
    {
        var ticket = Volatile.Read(ref receipt);
        return ticket != null && ticket.Token == token &&
            Interlocked.CompareExchange(ref receipt, null, ticket) == ticket ? ticket.Origin : null;
    }
}

internal static class CompletionEndpoints
{
    internal const string ReceiptPath = "/installation-complete";
    private const string Cookie = "Hydra.Completion";

    internal static void MapInstallationCompletion(this WebApplication app)
    {
        app.MapPost("/complete", async (HttpContext http, IAntiforgery antiforgery, InstallationCompletion service) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync();
            if (form["confirm"] != "yes" || !Guid.TryParse(form["attempt"], out var attempt))
                return Results.BadRequest();
            var ticket = await service.FinishAsync(attempt, http.RequestAborted);
            if (ticket == null) return Results.Redirect("/install/completion?failed=1");

            http.Response.Cookies.Delete("Hydra.Setup", new CookieOptions { Path = "/install" });
            http.Response.Cookies.Append(Cookie, ticket, new CookieOptions
            {
                HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict,
                Path = ReceiptPath, MaxAge = TimeSpan.FromMinutes(1)
            });
            // Shut down even if the operator closes the browser before following the receipt redirect.
            _ = StopLater(app.Lifetime);
            return Results.Redirect(ReceiptPath);
        });
        app.MapGet(ReceiptPath, IResult (HttpContext http, InstallationCompletion service) =>
        {
            var origin = service.Redeem(http.Request.Cookies[Cookie]);
            if (origin == null) return Results.NotFound();
            http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = ReceiptPath });
            http.Response.OnCompleted(() => { app.Lifetime.StopApplication(); return Task.CompletedTask; });
            return new RazorComponentResult<InstallationReceipt>(new { Origin = origin });
        });
    }

    private static async Task StopLater(IHostApplicationLifetime lifetime)
    {
        await Task.Delay(TimeSpan.FromMinutes(1));
        lifetime.StopApplication();
    }
}
