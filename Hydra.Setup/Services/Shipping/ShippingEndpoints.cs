using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;

namespace Hydra.Setup.Services.Shipping;

public static class ShippingEndpoints
{
    public static void MapShippingSetup(this WebApplication app) =>
        app.MapPost("/shipping/{action}", Handle).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8192));

    private static async Task<IResult> Handle(string action, HttpContext context, IAntiforgery antiforgery,
        IMemoryCache cache, IDataProtectionProvider protection, ConfigurationReview drafts)
    {
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
        var key = protection.CreateProtector("WizardDraft", context.Request.Cookies["Hydra.Setup"]!, "shipping");
        var previous = cache.Get<string>("shipping") is { } encrypted
            ? JsonSerializer.Deserialize<ShippingDraft>(key.Unprotect(encrypted)) : null;
        var currency = drafts.ShopCurrency(context.Request.Cookies["Hydra.Setup"]!);
        if (action == "read")
        {
            // Do not reinterpret a saved amount as a different currency.
            var changed = previous != null && previous.Currency != currency;
            var draft = changed || previous == null ? ShippingDraft.Defaults(currency) : previous;
            return Results.Json(new { draft, changed });
        }
        if (action is not ("skip" or "save" or "draft")) return Results.NotFound();
        var form = await context.Request.ReadFormAsync();
        string Field(string name) => form[name].ToString().Trim();
        var input = new ShippingDraft(Field("currency"), Field("policy"), Field("cost"),
            Field("thresholdEnabled") == "on", Field("threshold"), Field("paymentMode"), false);
        var error = input.Error(currency);
        if (input.Currency != currency || (action == "save" && error != null))
            return Results.Json(new Check("Shipping", error!, false));

        // Returning to variants preserves incomplete fields without marking them as ready.
        var saved = action == "save" || previous == (input with { Saved = true });
        var payload = JsonSerializer.Serialize(input with { Saved = saved });
        cache.Set("shipping", key.Protect(payload), SetupAccess.Lifetime);
        if (action is "skip" or "save")
            drafts.SetSkipped(context.Request.Cookies["Hydra.Setup"]!, "shipping", action == "skip");
        return Results.Json(new Check("Shipping", "Shipping configuration saved for this session.", true));
    }
}
