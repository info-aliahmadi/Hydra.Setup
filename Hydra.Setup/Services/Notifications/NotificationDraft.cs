using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Hydra.Setup.Services.Notifications;

public sealed record MailSettings(bool Enabled, string Host, string Port, string Security,
    string Username, string Password, bool Shared = false, string? Sender = null, string? Name = null);

public sealed record SmsSettings(bool Enabled, string Sid, string Token, string From);

public sealed record NotificationDraft(MailSettings Smtp, MailSettings Imap, SmsSettings Sms)
{
    public static readonly string[] Channels = ["smtp", "imap", "sms"];

    [System.Text.Json.Serialization.JsonIgnore]
    public MailSettings Incoming => Imap.Shared
        ? Imap with { Username = Smtp.Username, Password = Smtp.Password } : Imap;

    public bool Enabled(string channel) => channel switch
    {
        "smtp" => Smtp.Enabled,
        "imap" => Imap.Enabled,
        "sms" => Sms.Enabled,
        _ => false
    };

    public bool Matches(string channel, NotificationDraft previous) => channel switch
    {
        "smtp" => Smtp == previous.Smtp,
        "imap" => Incoming == previous.Incoming,
        "sms" => Sms == previous.Sms,
        _ => false
    };

    public static bool Email(string? value) => value is { Length: > 0 and <= 254 }
        && MailAddress.TryCreate(value, out var address) && address.Address == value && !HasBreak(value);

    public static bool Phone(string? value) => Regex.IsMatch(value ?? "", @"\A\+[1-9][0-9]{6,14}\z");
    private static bool HasBreak(string text) => text.Contains('\n') || text.Contains('\r');

    public string? Error(string channel)
    {
        if (!Enabled(channel)) return null;
        if (channel == "sms")
        {
            if (!Regex.IsMatch(Sms.Sid ?? "", @"\AAC[0-9a-fA-F]{32}\z") ||
                !Regex.IsMatch(Sms.Token ?? "", @"\A[0-9a-fA-F]{32}\z"))
                return "Enter the Twilio Account SID and Auth Token.";
            return Phone(Sms.From) ? null : "Enter a sender number with + and country code.";
        }

        if (channel == "imap" && Imap.Shared && !Smtp.Enabled)
            return "Enable SMTP or enter separate IMAP credentials.";
        var mail = channel == "smtp" ? Smtp : Incoming;
        if (string.IsNullOrWhiteSpace(mail.Host) || Uri.CheckHostName(mail.Host) == UriHostNameType.Unknown ||
            !int.TryParse(mail.Port, out var port) || port is < 1 or > 65535 ||
            mail.Security is not ("StartTls" or "SslOnConnect"))
            return "Check the mail server, port and encryption mode.";
        if (string.IsNullOrWhiteSpace(mail.Username) || HasBreak(mail.Username) || string.IsNullOrEmpty(mail.Password))
            return "Enter the mail username and password.";
        if (channel == "smtp" && (!Email(mail.Sender) || string.IsNullOrWhiteSpace(mail.Name) || HasBreak(mail.Name)))
            return "Enter a sender name and valid sender address.";
        return null;
    }
}
