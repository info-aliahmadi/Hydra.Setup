using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Hydra.Setup.Services.Notifications;

public sealed class MailProbe(Func<SmtpClient> createSmtp, Func<ImapClient> createImap)
{
    private static async Task LoginAsync(MailService client, MailSettings settings, CancellationToken token)
    {
        var mode = settings.Security == "StartTls" ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect;
        await client.ConnectAsync(settings.Host, int.Parse(settings.Port), mode, token);
        await client.AuthenticateAsync(settings.Username, settings.Password, token);
    }

    public async Task<Check> SmtpAsync(MailSettings settings, string? recipient, CancellationToken token)
    {
        using var client = createSmtp();
        await LoginAsync(client, settings, token);
        if (recipient == null) return new("smtp", "ProbeSmtp", true);

        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.Name, settings.Sender!));
        message.To.Add(new MailboxAddress("", recipient));
        message.Subject = "Hydra Setup test email";
        message.Body = new TextPart("plain") { Text = "This test email was requested from Hydra Setup." };
        await client.SendAsync(message, token);
        return new("smtp", "ProbeEmailSent", true);
    }

    public async Task<Check> ImapAsync(MailSettings settings, CancellationToken token)
    {
        using var client = createImap();
        await LoginAsync(client, settings, token);
        await client.Inbox.OpenAsync(FolderAccess.ReadOnly, token);
        return new("imap", "ProbeImap", true);
    }
}
