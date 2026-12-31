using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Hydra.Setup.Services.Notifications;
using Xunit;

namespace Hydra.Setup.Tests;

public class MailProbeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task LocalTlsServerDistinguishesLoginFromDelivery(bool imap, bool send)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = limit.Token;
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        // Windows Schannel requires an imported private key for server authentication.
        using var certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
        RemoteCertificateValidationCallback pin = (_, cert, _, _) => certificate.Equals(cert);
        var service = new MailProbe(() => new() { ServerCertificateValidationCallback = pin },
            () => new() { ServerCertificateValidationCallback = pin });
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var settings = new MailSettings(true, "127.0.0.1", port.ToString(), "SslOnConnect", "user", "pass",
            false, "sender@example.com", "Shop");
        var commands = new List<string>();
        var server = Task.Run(async () =>
        {
            using var connection = await listener.AcceptTcpClientAsync(token);
            using var tls = new SslStream(connection.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
            using var reader = new StreamReader(tls);
            using var writer = new StreamWriter(tls) { AutoFlush = true, NewLine = "\r\n" };
            await writer.WriteLineAsync(imap ? "* OK [CAPABILITY IMAP4rev1 AUTH=PLAIN SASL-IR] ready" : "220 localhost");
            while (await reader.ReadLineAsync(token) is { } line)
            {
                var words = line.Split(' ');
                var command = words[imap ? 1 : 0];
                commands.Add(command);
                if (imap)
                {
                    var prefix = command switch
                    {
                        "CAPABILITY" => "* CAPABILITY IMAP4rev1 AUTH=PLAIN SASL-IR\r\n",
                        "LIST" => "* LIST (\\HasNoChildren) \"/\" \"INBOX\"\r\n",
                        "EXAMINE" => "* 0 EXISTS\r\n* 0 RECENT\r\n",
                        _ => ""
                    };
                    await writer.WriteLineAsync(prefix + words[0] + " OK " + (command == "EXAMINE" ? "[READ-ONLY] " : "") + "done");
                    if (command == "EXAMINE") break;
                }
                else if (command == "DATA")
                {
                    await writer.WriteLineAsync("354 proceed");
                    while (await reader.ReadLineAsync(token) is { } data && data != ".") { }
                    await writer.WriteLineAsync("250 accepted");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync(command switch
                    {
                        "EHLO" => "250-localhost\r\n250 AUTH PLAIN",
                        "AUTH" => "235 authenticated",
                        _ => "250 OK"
                    });
                    if (command == "AUTH" && !send) break;
                }
            }
        }, token);
        var probe = imap ? service.ImapAsync(settings, token)
            : service.SmtpAsync(settings, send ? "recipient@example.com" : null, token);
        await Task.WhenAll(server, probe);
        var result = await probe;
        Assert.True(result.Ready);
        Assert.Equal(send, commands.Contains("DATA"));
        Assert.Equal(imap, commands.Contains("EXAMINE"));
        Assert.DoesNotContain("FETCH", commands);
        Assert.DoesNotContain("SELECT", commands);
    }
}
