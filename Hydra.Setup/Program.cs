using Hydra.Setup.Services.Completion;
using Hydra.Setup.Services.Initialization;
using Hydra.Setup.Services.Generation;
using Hydra.Setup.Services.Wallet;
using Hydra.Setup.Services.Shipping;
using Hydra.Setup.Components;
using Hydra.Setup.Services.Payments;
using Hydra.Setup.Services.Notifications;
using Hydra.Setup.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
// A second local preview can run without interrupting an existing setup session.
var port = builder.Configuration.GetValue("SetupPort", 8085);
builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(port));
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddScoped<SystemChecks>();
builder.Services.AddScoped<DatabaseProbe>();
builder.Services.AddMemoryCache();
builder.Services.AddNotificationSetup();
builder.Services.AddPaymentSetup();
builder.Services.AddSingleton<ShopDraft>();
builder.Services.AddScoped<ConfigurationReview>();
builder.Services.AddScoped<ConfigurationStage>();
builder.Services.AddSingleton<IDatabaseWorker, DatabaseWorker>();
builder.Services.AddSingleton<InstallationJournal>();
builder.Services.AddSingleton(new SetupAccess(TimeProvider.System));
builder.Services.AddSingleton<InstallationCompletion>();
builder.Services.AddHttpClient<DeploymentChecks>(client => client.Timeout = TimeSpan.FromSeconds(6))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false
    });
builder.Services.AddSingleton<DatabaseInitialization>();

builder.Services.AddAntiforgery(o => o.Cookie.Path = "/install");

var app = builder.Build();
var journal = app.Services.GetRequiredService<InstallationJournal>();
if (journal.Locked)
{
    Console.WriteLine("Installation is complete. Setup is locked.");
    return;
}
var gate = app.Services.GetRequiredService<SetupAccess>();
Console.WriteLine($"Installation code (15 minutes): {gate.Issue()}");
Console.WriteLine($"Open http://localhost:{port}/install");

app.UsePathBase("/install");
app.Use(async (context, next) =>
{
    var request = context.Request;
    var isReceipt = !request.PathBase.HasValue && request.Path == CompletionEndpoints.ReceiptPath;
    if ((!isReceipt && (!request.PathBase.HasValue || journal.Locked)) || request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
    {
        context.Response.StatusCode = 404;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (isReceipt)
    {
        await next();
        return;
    }
    var database = context.RequestServices.GetRequiredService<DatabaseInitialization>();
    if (request.Path.Value is "" or "/")
    {
        if (gate.Allows(request.Cookies["Hydra.Setup"]))
        {
            context.Response.Redirect(database.State == null ? "/install/requirements" : "/install/progress");
            return;
        }
    }
    else if (request.Path.Value is not ("/unlock" or "/setup.css") &&
             !request.Path.StartsWithSegments("/fonts") &&
             !gate.Allows(request.Cookies["Hydra.Setup"]))
    {
        context.Response.StatusCode = 401;
        return;
    }
    // Freeze wizard mutations after confirmation so a second tab cannot retarget the install.
    if (database.State != null && HttpMethods.IsGet(request.Method) && request.Path.Value is
        "/requirements" or "/database" or "/shop" or "/variants" or "/shipping" or "/notifications" or
        "/payment" or "/wallet" or "/administrator" or "/review")
    {
        context.Response.Redirect("/install/progress");
        return;
    }
    if (HttpMethods.IsPost(request.Method) && request.Path != "/unlock" && database.State != null &&
        (request.Path == "/complete" ? !database.Completed || database.Running :
        (request.Path != "/database/retry" && request.Path != "/database/correct") || database.Running || database.Completed))
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        return;
    }
    await next();
});
app.UseRouting();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapNotificationSetup();
app.MapPaymentSetup();
app.MapShippingSetup();
app.MapWalletSetup();
app.MapDatabaseInitialization();
app.MapInstallationCompletion();

app.MapPost("/configuration/generate", async (HttpContext context, IAntiforgery antiforgery, ConfigurationStage stage) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    try
    {
        if (stage.Generate(context.Request.Cookies["Hydra.Setup"]!))
            return Results.Redirect("/install/review#configuration");
    }
    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException
        or System.Security.Cryptography.CryptographicException or FormatException)
    {
        // Binding errors may contain private values. Only report the failure category.
        app.Logger.LogWarning("Configuration generation failed ({Category})", ex.GetType().Name);
    }
    return Results.Redirect("/install/review?generation=failed#configuration");
});

app.MapPost("/unlock", async (HttpContext context, IAntiforgery antiforgery, DatabaseInitialization database) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    var session = gate.Redeem(form["code"].ToString());
    if (session is null) return Results.Redirect("/install/?failed=1");
    context.Response.Cookies.Append("Hydra.Setup", session, new CookieOptions
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/install",
        Secure = context.Request.IsHttps, MaxAge = SetupAccess.Lifetime
    });
    return Results.Redirect(database.State == null ? "/install/requirements" : "/install/progress");
});
app.MapPost("/requirements/continue", async (HttpContext context, IAntiforgery antiforgery, ConfigurationReview review) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    review.SetSkipped(context.Request.Cookies["Hydra.Setup"]!, "requirements", form["choice"] == "skip");
    return Results.Redirect("/install/database");
});
app.MapPost("/database/test", async (HttpContext context, IAntiforgery antiforgery, DatabaseProbe probe,
    ConfigurationReview review) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    var result = await probe.TestAsync(form["Host"], form["Port"], form["DatabaseName"],
        form["Username"], form["Password"], form["CreateIfMissing"] == "yes", context.RequestAborted);
    review.RecordProbe(context.Request.Cookies["Hydra.Setup"]!, form, result);
    return Results.Json(result);
});
app.MapPost("/administrator/save", async (HttpContext context, IAntiforgery antiforgery,
    IMemoryCache cache, IDataProtectionProvider protection) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    var name = form["Name"].ToString().Trim();
    var email = form["Email"].ToString().Trim();
    var phone = form["Phone"].ToString().Trim();
    var password = form["Password"].ToString();
    var result = Administrator.Validate(name, email, phone, password, form["ConfirmPassword"].ToString());
    if (result.Ready)
    {
        var protector = protection.CreateProtector("WizardDraft", context.Request.Cookies["Hydra.Setup"]!, "administrator");
        var payload = JsonSerializer.Serialize(new { Name = name, Email = email, Phone = phone, Password = password });
        var encrypted = protector.Protect(payload);
        cache.Set("administrator", encrypted, SetupAccess.Lifetime);
        cache.Set("administrator.saved", encrypted, SetupAccess.Lifetime);
    }
    return Results.Json(result);
}).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32768));
app.MapPost("/draft/{step:regex(^(database|shop|variants|administrator)$)}/{action:regex(^(save|read|continue)$)}",
    async (string step, string action, HttpContext context, IAntiforgery antiforgery,
        IMemoryCache cache, IDataProtectionProvider protection, ConfigurationReview review) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    var session = context.Request.Cookies["Hydra.Setup"]!;
    var protector = protection.CreateProtector("WizardDraft", session, step);
    if (action == "read")
    {
        return cache.TryGetValue(step, out var stored) && stored is string encrypted
            ? Results.Content(protector.Unprotect(encrypted), "application/json")
            : Results.NoContent();
    }
    var form = await context.Request.ReadFormAsync();
    var payload = form["draft"].ToString();
    if (payload.Length is 0 or > 1_500_000) return Results.BadRequest();
    if (!ConfigurationReview.ValidDraft(step, payload)) return Results.BadRequest();
    cache.Set(step, protector.Protect(payload), SetupAccess.Lifetime);
    // Forward navigation must match the last successful probe. Never create a database on Next.
    if (action == "continue")
    {
        var section = review.Build(session).Single(item => item.Path == step);
        return Results.Json(new Check(step, section.Status, section.Ready));
    }
    return Results.NoContent();
}).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(1_600_000));
app.MapPost("/shop/save", async (HttpContext context, IAntiforgery antiforgery, ShopDraft draft,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    var result = await draft.SaveAsync(await context.Request.ReadFormAsync());
    if (result.Ready) cache.Remove("shop");
    return Results.Json(result);
}).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(1_200_000));
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
