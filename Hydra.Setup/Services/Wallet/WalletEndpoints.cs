using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;

namespace Hydra.Setup.Services.Wallet;

public static class WalletEndpoints
{
    public static void MapWalletSetup(this WebApplication app) =>
        app.MapPost("/wallet/{action}", Handle).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8192));

    private static async Task<IResult> Handle(string action, HttpContext context, IAntiforgery antiforgery,
        IMemoryCache cache, IDataProtectionProvider protection, ConfigurationReview drafts)
    {
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
        var key = protection.CreateProtector("WizardDraft", context.Request.Cookies["Hydra.Setup"]!, "wallet");
        var previous = cache.Get<string>("wallet") is { } encrypted
            ? JsonSerializer.Deserialize<WalletDraft>(key.Unprotect(encrypted)) : null;
        var terms = drafts.WalletContext(context.Request.Cookies["Hydra.Setup"]!);
        var currency = terms.Currency;
        if (action == "read")
        {
            // Do not reinterpret a saved amount as a different currency.
            var changed = previous != null && previous.Currency != currency;
            var draft = changed || previous == null ? WalletDraft.Defaults(terms) : previous;
            return Results.Json(new { draft, changed, terms });
        }
        if (action is not ("skip" or "save" or "draft")) return Results.NotFound();
        var form = await context.Request.ReadFormAsync();
        string Field(string name) => form[name].ToString().Trim();
        bool On(string name) => Field(name) == "on";
        AmountDraft Range(string name) => new(On(name), Field(name + "Minimum"), Field(name + "Maximum"), Field(name + "Presets"));
        var input = new WalletDraft(Field("currency"), On("enabled"), On("checkout"), On("partial"),
            Range("topUp"), Range("withdrawal"), On("cards"), Range("purchase"), On("redeem"),
            On("email"), Field("months"), false);
        var error = input.Error(terms);
        if (input.Currency != currency || (action == "save" && error != null))
            return Results.Json(new Check("Wallet", error!, false));

        // Returning to payment preserves incomplete fields without marking them as ready.
        var saved = action == "save" || previous == (input with { Saved = true });
        var payload = JsonSerializer.Serialize(input with { Saved = saved });
        cache.Set("wallet", key.Protect(payload), SetupAccess.Lifetime);
        if (action is "skip" or "save")
            drafts.SetSkipped(context.Request.Cookies["Hydra.Setup"]!, "wallet", action == "skip");
        return Results.Json(new Check("Wallet", "Wallet configuration saved for this session.", true));
    }
}
