using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace Hydra.Setup.Services.Notifications;

public sealed class NotificationStore(IMemoryCache cache, IDataProtectionProvider protection)
{
    private IDataProtector Protector(string session) =>
        protection.CreateProtector("WizardDraft", session, "notifications");

    public void Put(string session, NotificationDraft draft, string key = "draft") =>
        cache.Set("notifications." + key, Protector(session).Protect(JsonSerializer.Serialize(draft)), SetupAccess.Lifetime);

    public NotificationDraft? Get(string session, string key = "draft") =>
        cache.Get<string>("notifications." + key) is { } data
            ? JsonSerializer.Deserialize<NotificationDraft>(Protector(session).Unprotect(data)) : null;

    public void Forget(string channel) => cache.Remove("notifications." + channel);

    public bool Verified(string session, NotificationDraft draft, string channel) =>
        draft.Enabled(channel) && Get(session, channel) is { } previous && draft.Matches(channel, previous);

    public ReviewSection Review(string session)
    {
        var draft = Get(session);
        var saved = draft != null && draft == Get(session, "saved");
        string Status(string channel, string? detail)
        {
            if (draft == null) return "Not configured";
            if (!draft.Enabled(channel)) return "Disabled";
            var state = Verified(session, draft, channel) ? "Verified" : "Unverified";
            return $"{detail} · {state}";
        }
        var pending = draft != null && NotificationDraft.Channels.Any(c => draft.Enabled(c) && !Verified(session, draft, c));
        return new("Notifications", "notifications", saved,
            !saved ? "Save your choices or continue with all services disabled." :
            pending ? "Saved. Some connections have not been verified." : "Notification preferences saved.",
            ("SMTP", Status("smtp", draft?.Smtp.Host)), ("IMAP", Status("imap", draft?.Imap.Host)),
            ("SMS", Status("sms", "Twilio")));
    }
}
