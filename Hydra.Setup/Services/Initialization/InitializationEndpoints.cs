using Hydra.Setup.Services.Generation;
using Microsoft.AspNetCore.Antiforgery;

namespace Hydra.Setup.Services.Initialization;

internal static class InitializationEndpoints
{
    internal static void MapDatabaseInitialization(this WebApplication app)
    {
        // Status contains only public stage information. The encrypted package stays server-side.
        app.MapGet("/progress/status", (DatabaseInitialization job) =>
            Results.Json(new { step = job.State?.Step ?? 0, running = job.Running, result = job.ResultKey }));

        app.MapPost("/database/initialize", async (HttpContext http, IAntiforgery antiforgery,
            ConfigurationStage stage, ConfigurationReview review, DatabaseInitialization initialization) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync();
            if (form["confirm"] != "yes") return Results.BadRequest();
            initialization.Start(http.Request.Cookies["Hydra.Setup"]!, form["revision"].ToString(), stage, review);
            return Results.Redirect(initialization.State == null ? "/install/review#initialization" : "/install/progress");
        });

        app.MapPost("/database/correct", async (HttpContext http, IAntiforgery antiforgery, DatabaseInitialization job) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync();
            if (!Guid.TryParse(form["attempt"], out var id) || !job.Correct(id)) return Results.Conflict();
            return Results.Redirect("/install/database");
        });

        app.MapPost("/database/retry", async (HttpContext http, IAntiforgery antiforgery, DatabaseInitialization job) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync();
            if (!Guid.TryParse(form["attempt"], out var id)) return Results.BadRequest();
            return Results.Redirect(job.Retry(id, form["password"].ToString())
                ? "/install/progress" : "/install/progress?retry=failed");
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32768));
    }
}
