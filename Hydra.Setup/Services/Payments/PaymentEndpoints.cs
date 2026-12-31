using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;

namespace Hydra.Setup.Services.Payments;

public static class PaymentEndpoints
{
    public static void AddPaymentSetup(this IServiceCollection services) =>
        services.AddHttpClient<PayPalProbe>(client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    public static void MapPaymentSetup(this WebApplication app) =>
        app.MapPost("/payment/{action}", Handle).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32768));

    private static async Task<IResult> Handle(string action, HttpContext context, IAntiforgery antiforgery, ConfigurationReview review,
        IMemoryCache cache, IDataProtectionProvider protection, ShopDraft shop, PayPalProbe paypal)
    {
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
        // Scope the encrypted settings and the verified snapshot to this installation session.
        var key = protection.CreateProtector("WizardDraft", context.Request.Cookies["Hydra.Setup"]!, "payment");
        PaymentDraft? Read(string name) => cache.Get<string>(name) is { } data
            ? JsonSerializer.Deserialize<PaymentDraft>(key.Unprotect(data)) : null;
        if (action == "read")
        {
            var current = Read("payment");
            return Results.Json(new { draft = current, verified = current?.MatchesPayPal(Read("payment.test")) == true });
        }
        if (action is not ("skip" or "draft" or "save" or "test")) return Results.NotFound();
        var form = await context.Request.ReadFormAsync();
        string Field(string name) => form[name].ToString();
        // Ignore stale processor fields when the user disables checkout.
        var method = Field("paymentMethod");
        if (method is not ("Disabled" or "Online")) return Results.BadRequest();
        var draft = new PaymentDraft(method, method == "Online" ? Field("provider") : null, Field("mode"), Field("clientId").Trim(),
            Field("clientSecret"), Field("merchantId").Trim(), Field("zarinpalMode"), false);
        if (draft.Provider is not (null or "" or "PayPal" or "Zarinpal")) return Results.BadRequest();
        var error = draft.Error(shop.Current.Currency, credentialsOnly: action == "test");
        // Testing or navigating back must not mark edited settings as saved.
        var saved = draft.Error(shop.Current.Currency) == null && (action == "save" || Read("payment") == (draft with { Saved = true }));
        draft = draft with { Saved = saved };
        var encrypted = key.Protect(JsonSerializer.Serialize(draft));
        cache.Set("payment", encrypted, SetupAccess.Lifetime);
        if (action == "skip") review.SetSkipped(context.Request.Cookies["Hydra.Setup"]!, "payment", true);
        if (action is "draft" or "skip") return Results.NoContent();
        if (error != null) return Results.Json(new Check("Payment", error, false));
        if (action == "save") review.SetSkipped(context.Request.Cookies["Hydra.Setup"]!, "payment", false);
        if (action == "save") return Results.Json(new Check("Payment", "Payment preferences saved for this session.", true));
        if (draft.Provider != "PayPal") return Results.BadRequest();
        cache.Remove("payment.test");
        try
        {
            var result = await paypal.VerifyAsync(draft, context.RequestAborted);
            if (result.Ready) cache.Set("payment.test", encrypted, SetupAccess.Lifetime);
            return Results.Json(result);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return Results.Json(new Check("PayPal", "Could not verify credentials. Check connectivity and try again.", false));
        }
    }
}
