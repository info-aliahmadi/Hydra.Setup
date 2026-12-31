using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Hydra.Setup.Services.Notifications;

public static class NotificationEndpoints
{
    // Keep setup usable before the shop language or database has been configured.
    private static readonly System.Resources.ResourceManager Messages = new(
        "Hydra.Setup.Services.Notifications.Verification", typeof(NotificationEndpoints).Assembly);

    public static string Message(string key, string? language)
    {
        var code = language?.Split('-')[0].ToLowerInvariant();
        var culture = System.Globalization.CultureInfo.GetCultureInfo(code is "fa" or "ar" ? code : "en");
        return Messages.GetString(key, culture) ?? key;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void AddNotificationSetup(this IServiceCollection services)
    {
        services.AddSingleton<NotificationStore>();
        services.AddSingleton<SendCooldown>();
        services.AddTransient(_ => new MailProbe(() => new MailKit.Net.Smtp.SmtpClient(),
            () => new MailKit.Net.Imap.ImapClient()));
        services.AddHttpClient<TwilioProbe>().ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false });
    }

    public static void MapNotificationSetup(this WebApplication app) =>
        app.MapPost("/notifications/{action}", Handle).WithMetadata(new RequestSizeLimitAttribute(65536));

    private static async Task<IResult> Handle(string action, HttpContext context, IAntiforgery antiforgery, ConfigurationReview review,
        NotificationStore store, MailProbe mail, TwilioProbe sms, SendCooldown cooldown)
    {
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
        var session = context.Request.Cookies["Hydra.Setup"]!;
        if (action == "read")
        {
            var current = store.Get(session);
            return Results.Json(new { draft = current, verified = NotificationDraft.Channels
                .Where(c => current != null && store.Verified(session, current, c)).ToArray() });
        }
        var form = await context.Request.ReadFormAsync();
        NotificationDraft? draft;
        try { draft = JsonSerializer.Deserialize<NotificationDraft>(form["draft"].ToString(), Json); }
        catch (JsonException) { return Results.BadRequest(); }
        if (draft is not { Smtp: not null, Imap: not null, Sms: not null }) return Results.BadRequest();
        if (action is not ("skip" or "draft" or "save" or "test" or "send")) return Results.NotFound();
        store.Put(session, draft);
        if (action == "skip") review.SetSkipped(context.Request.Cookies["Hydra.Setup"]!, "notifications", true);
        if (action is "draft" or "skip") return Results.NoContent();
        if (action == "save")
        {
            foreach (var key in NotificationDraft.Channels)
                if (draft.Error(key) is { } problem) return Results.Json(new Check(key, problem, false));
            store.Put(session, draft, "saved");
            review.SetSkipped(session, "notifications", false);
            return Results.Json(new Check("notifications", "Preferences saved for this setup session.", true));
        }

        var channel = form["channel"].ToString();
        if (!draft.Enabled(channel)) return Results.BadRequest();
        if (draft.Error(channel) is { } error) return Results.Json(new Check(channel, error, false));
        var language = context.Request.GetTypedHeaders().AcceptLanguage?
            .OrderByDescending(x => x.Quality ?? 1).FirstOrDefault()?.Value.ToString();
        string? recipient = null;
        if (action == "send")
        {
            recipient = form["recipient"].ToString().Trim();
            if (channel == "imap" || !(channel == "sms" ? NotificationDraft.Phone(recipient) : NotificationDraft.Email(recipient)))
                return Results.Json(new Check(channel, Message("ProbeRecipient", language), false));
            if (!cooldown.TryStart(channel)) return Results.Json(new Check(channel, Message("ProbeSendSlow", language), false));
        }
        else if (!cooldown.TryStart(channel, false))
            return Results.Json(new Check(channel, Message("ProbeSlow", language), false));
        store.Forget(channel);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        Check result;
        try
        {
            result = channel switch
            {
                "smtp" => await mail.SmtpAsync(draft.Smtp, recipient, limit.Token),
                "imap" => await mail.ImapAsync(draft.Incoming, limit.Token),
                _ => await sms.RunAsync(draft.Sms, recipient, limit.Token)
            };
        }
        catch (Exception ex)
        {
            var reason = ex switch
            {
                OperationCanceledException => "ProbeTimeout",
                MailKit.Security.SslHandshakeException => "ProbeTls",
                MailKit.Security.AuthenticationException => "ProbeLogin",
                _ => "ProbeFailed"
            };
            result = new(channel, reason, false);
        }
        result = result with { Value = Message(result.Value, language) };
        if (result.Ready) store.Put(session, draft, channel);
        return Results.Json(result);
    }
}

// One installation session per process. Keep accidental double clicks from sending twice.
public sealed class SendCooldown
{
    private readonly Dictionary<string, long> next = new();
    public bool TryStart(string channel, bool send = true)
    {
        channel += send ? ":send" : ":check";
        lock (next)
        {
            var now = Environment.TickCount64;
            if (next.TryGetValue(channel, out var deadline) && now < deadline) return false;
            next[channel] = now + (send ? 30000 : 5000);
            return true;
        }
    }
}
