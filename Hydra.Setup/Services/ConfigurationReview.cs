using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace Hydra.Setup.Services;

public sealed record ReviewSection(string Title, string Path, bool Ready, string Status,
    params (string Label, string? Value)[] Rows);

public sealed class ConfigurationReview(IMemoryCache cache, IDataProtectionProvider protection, ShopDraft shop)
{
    // Skip decisions are independent of encrypted drafts so returning to edit is reversible.
    public static bool Optional(string step) => step is "shipping" or "notifications" or "payment" or "wallet" or "requirements";

    public bool Skipped(string session, string step) =>
        Optional(step) && cache.Get<bool>((session, step, "skip"));

    public void SetSkipped(string session, string step, bool skipped)
    {
        if (!Optional(step)) throw new ArgumentException("This step is required.", nameof(step));
        cache.Set((session, step, "skip"), skipped, SetupAccess.Lifetime);
    }

    internal sealed record Database(string Host, string Port, string DatabaseName, string Username,
        string Password, bool CreateIfMissing);
    private sealed record Admin(string Name, string Email, string Phone, string Password, string? ConfirmPassword);
    private sealed record Store(string Name, string Domain, string Email, string Language, string Currency,
        string Zone, string RemoveLogo, JsonElement upload);
    private sealed record Probe(Database Settings, Check Result);

    public static bool ValidDraft(string step, string payload)
    {
        try
        {
            if (step == "variants")
                return JsonSerializer.Deserialize<VariantDraft>(payload) is { Types.Length: <= 50 } draft &&
                    (!draft.Saved || draft.IsValid());
            var type = step switch
            {
                "database" => typeof(Database),
                "administrator" => typeof(Admin),
                _ => typeof(Store)
            };
            return JsonSerializer.Deserialize(payload, type) != null;
        }
        catch (JsonException) { return false; }
    }

    public void RecordProbe(string session, IFormCollection form, Check result)
    {
        var settings = new Database(form["Host"].ToString(), form["Port"].ToString(),
            form["DatabaseName"].ToString(), form["Username"].ToString(),
            form["Password"].ToString(), form["CreateIfMissing"] == "yes");
        var protector = protection.CreateProtector("WizardDraft", session, "database");
        cache.Set("database", protector.Protect(JsonSerializer.Serialize(settings)), SetupAccess.Lifetime);
        cache.Set("database.test", protector.Protect(JsonSerializer.Serialize(new Probe(settings, result))),
            SetupAccess.Lifetime);
    }

    private T? Read<T>(string session, string step, string suffix = "") where T : class
    {
        if (cache.Get<string>(step + suffix) is not { } encrypted) return null;
        var protector = protection.CreateProtector("WizardDraft", session, step);
        return JsonSerializer.Deserialize<T>(protector.Unprotect(encrypted));
    }

    // Only the in-process installer may read the validated credential for the Identity worker.
    internal string? PasswordFor(string session, Generation.ProductionFiles files)
    {
        var admin = Read<Admin>(session, "administrator", ".saved");
        if (admin == null) return null;
        using var seed = JsonDocument.Parse(files.Seed);
        var owner = seed.RootElement.GetProperty("Administrator").Deserialize<Generation.Owner>();
        return owner == new Generation.Owner(admin.Name, admin.Email, admin.Phone) ? admin.Password : null;
    }

    public Wallet.WalletContext WalletContext(string session)
    {
        var payment = Read<Payments.PaymentDraft>(session, "payment");
        var currency = ShopCurrency(session);
        var provider = !Skipped(session, "payment") && payment is { Saved: true, Method: "Online" } && payment.Error(currency) == null
            ? payment.Provider : null;
        var notifications = new Notifications.NotificationStore(cache, protection);
        var mail = notifications.Get(session);
        return new(currency, provider, !Skipped(session, "notifications") && mail?.Smtp.Enabled == true && mail == notifications.Get(session, "saved"));
    }

    // Navigation preserves a draft even when the shop form has not been submitted.
    public string ShopCurrency(string session)
    {
        var selected = Read<Store>(session, "shop")?.Currency;
        return selected != null && ShopDraft.Currencies.ContainsKey(selected) ? selected : shop.Current.Currency;
    }

    public ReviewSection[] Build(string session) => Inspect(session, out _);

    // Take generation inputs from the same drafts we review. Skipped drafts never supply credentials.
    internal Generation.InstallationInputs? Capture(string session)
    {
        Inspect(session, out var inputs);
        return inputs;
    }

    private ReviewSection[] Inspect(string session, out Generation.InstallationInputs? inputs)
    {
        inputs = null;
        var db = Read<Database>(session, "database");
        var test = Read<Probe>(session, "database", ".test");
        var tested = test != null && test.Settings == db;
        var saved = shop.Current;
        var store = Read<Store>(session, "shop") ?? new Store(saved.Name, saved.Domain, saved.Email,
            saved.Language, saved.Currency, saved.Zone, "no", default);
        var uploaded = store.upload.ValueKind == JsonValueKind.Object;
        var logoRemoved = store.RemoveLogo == "yes";
        var shopSaved = saved.Name.Length > 0 && !uploaded && !(logoRemoved && saved.Logo != null) &&
            saved == new ShopSettings(store.Name?.Trim() ?? "", store.Domain?.Trim().ToLowerInvariant() ?? "",
                store.Email?.Trim() ?? "", store.Language, store.Currency, store.Zone, saved.Logo);
        var variants = Read<VariantDraft>(session, "variants");
        var ready = variants is { Saved: true } && variants.IsValid();
        var active = variants?.Types.Where(t => t is { IsEnabled: true }).ToArray() ?? [];
        var admin = Read<Admin>(session, "administrator");
        var original = Read<Admin>(session, "administrator", ".saved");
        var adminSaved = admin != null && original != null &&
            (admin.ConfirmPassword == null || admin.ConfirmPassword == admin.Password) &&
            original == (admin with { Name = admin.Name?.Trim() ?? "", Email = admin.Email?.Trim() ?? "",
                Phone = admin.Phone?.Trim() ?? "", ConfirmPassword = null });

        var shipping = Read<Shipping.ShippingDraft>(session, "shipping");
        var notifications = new Notifications.NotificationStore(cache, protection);
        var mail = notifications.Get(session);
        var payment = Read<Payments.PaymentDraft>(session, "payment");
        var wallet = Read<Wallet.WalletDraft>(session, "wallet");
        var context = WalletContext(session);
        ReviewSection[] sections = [
            new("PostgreSQL", "database", tested && test!.Result.Ready,
                tested ? test!.Result.Value : "Test the current connection settings.",
                ("Host", db?.Host), ("Port", db?.Port), ("Database", db?.DatabaseName),
                ("Username", db?.Username), ("Create if missing", db == null ? null : db.CreateIfMissing ? "Yes" : "No")),
            new("Shop", "shop", shopSaved, shopSaved ? "Configuration saved." : "Complete and save the shop configuration.",
                ("Shop name", store.Name), ("Domain", store.Domain), ("Contact", store.Email),
                ("Language", ShopDraft.Languages.GetValueOrDefault(store.Language ?? "")),
                ("Currency", store.Currency), ("Time zone", store.Zone),
                ("Logo", uploaded ? "Pending save" : logoRemoved || saved.Logo == null ? "None" : "Uploaded")),
            new("Product variants", "variants", ready, ready ? "Options saved." : "Choose and save product options.",
                ("Template", variants?.Template),
                ("SKU options", string.Join(", ", active.Where(t => t.IsVariant).OrderBy(t => t.DisplayOrder).Select(t => t.DisplayName))),
                ("Shop filters", string.Join(", ", active.Where(t => t.Filterable).Select(t => t.DisplayName)))),
            Shipping.ShippingDraft.Review(shipping, ShopCurrency(session)),
            notifications.Review(session),
            Payments.PaymentDraft.Review(payment,
                Read<Payments.PaymentDraft>(session, "payment", ".test"), saved.Currency),
            Wallet.WalletDraft.Review(wallet, context),
            new("Administrator", "administrator", adminSaved,
                adminSaved ? "Details saved. No account has been created." : "Complete and save the administrator details.",
                ("Name", admin?.Name), ("Sign-in email", admin?.Email), ("Phone", admin?.Phone))
        ];
        var reviewed = sections.Select(section => Skipped(session, section.Path)
            ? section with { Ready = true, Status = "Skipped. Edit and save to include this section.", Rows = [] }
            : section).ToArray();
        if (reviewed.All(section => section.Ready) && db != null && original != null && variants != null)
        {
            inputs = new(db, saved, variants, new(original.Name, original.Email, original.Phone),
                Skipped(session, "shipping") ? null : shipping,
                Skipped(session, "notifications") ? null : mail,
                Skipped(session, "payment") ? null : payment,
                Skipped(session, "wallet") ? null : wallet);
        }
        return reviewed;
    }
}
