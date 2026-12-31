using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hydra.Setup.Services.Notifications;
using Hydra.Setup.Services.Payments;
using Hydra.Setup.Services.Shipping;
using Hydra.Setup.Services.Wallet;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;

namespace Hydra.Setup.Services.Generation;

internal sealed record Owner(string Name, string Email, string Phone);
internal sealed record InstallationInputs(ConfigurationReview.Database Database, ShopSettings Shop,
    VariantDraft Variants, Owner Administrator, ShippingDraft? Shipping, NotificationDraft? Notifications,
    PaymentDraft? Payment, WalletDraft? Wallet);

internal sealed record SigningKeys(Guid InstallationId, string Bearer, string NextAuth, string PublicPush, string PrivatePush)
{
    internal static SigningKeys Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = key.ExportParameters(true);
        // Web Push uses an uncompressed P-256 point and a separate private scalar.
        return new(Guid.NewGuid(), RandomNumberGenerator.GetHexString(128), RandomNumberGenerator.GetHexString(64),
            WebEncoders.Base64UrlEncode([4, ..pair.Q.X!, ..pair.Q.Y!]), WebEncoders.Base64UrlEncode(pair.D!));
    }
}

internal sealed record ProductionFiles(string Backend, string Frontend, string Seed);

internal static class ProductionConfiguration
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static ProductionFiles Render(InstallationInputs inputs, SigningKeys keys)
    {
        var shop = inputs.Shop;
        var origin = "https://" + shop.Domain;
        var currency = shop.Currency;
        var payment = inputs.Payment;
        var mail = inputs.Notifications;
        if (payment?.Error(currency) != null || !inputs.Variants.IsValid() ||
            mail != null && NotificationDraft.Channels.Any(channel => mail.Error(channel) != null))
            throw new InvalidOperationException();

        var context = new WalletContext(currency, payment?.Provider, mail?.Smtp.Enabled == true);
        var wallet = inputs.Wallet ?? WalletDraft.Defaults(context) with
        {
            Enabled = false, Checkout = false, Partial = false, Cards = false, Redeem = false, Email = false,
            TopUp = AmountDraft.Defaults(currency, false), Withdrawal = AmountDraft.Defaults(currency, false),
            Purchase = AmountDraft.Defaults(currency, false)
        };
        var settings = JsonSerializer.SerializeToNode(wallet.Configuration(context))!.AsObject();
        var rate = (inputs.Shipping ?? ShippingDraft.Defaults(currency)).Configuration(currency);
        var api = origin + "/api";
        var backend = JsonSerializer.SerializeToNode(new
        {
            // Use one stable protection purpose for the worker and the deployed shop.
            // The public reverse proxy and local deployment probes use different Host headers.
            AllowedHosts = shop.Domain + ";localhost;127.0.0.1",
            Installation = new { Managed = true },
            DataProtection = new { ApplicationName = "Hydra.Shop." + keys.InstallationId.ToString("N") },
            ConnectionStrings = new { DefaultConnection = Connection(inputs.Database) },
            CoreOrigin = new { Url = origin },
            GeneralSetting = new { ShopSetting = new { shop.Name, shop.Domain, DefaultCurrency = currency,
                DefaultLanguage = ShopDraft.Languages[shop.Language], DefaultCountryId = 100,
                DefaultMeasure = "Number", DefaultTheme = "Light" } },
            OrderSetting = new { ShippingSetting = rate },
            Authentication = new
            {
                Schemes = new { Bearer = new { Authority = api, ValidIssuer = api, ValidAudiences = origin,
                    Secret = keys.Bearer, ExpirationMinutes = 30 } },
                Payment = Payment(payment, origin)
            },
            NotificationSetting = new
            {
                SmtpSetting = Mail(mail?.Smtp, 587), ImapSetting = Mail(mail?.Incoming, 993),
                SmsSetting = new { IsEnabled = mail?.Sms.Enabled == true,
                    AccountSid = mail?.Sms.Enabled == true ? mail.Sms.Sid : "",
                    AuthToken = mail?.Sms.Enabled == true ? mail.Sms.Token : "",
                    FromNumber = mail?.Sms.Enabled == true ? mail.Sms.From : "" }
            },
            WebPush = new { Subject = "mailto:" + shop.Email, PublicKey = keys.PublicPush, PrivateKey = keys.PrivatePush }
        })!.AsObject();
        foreach (var item in settings) backend[item.Key] = item.Value?.DeepClone();

        // Pass installation values to Node at startup. Keep secrets out of browser bundles.
        var frontend = string.Join('\n',
            "NODE_ENV=production", "HYDRA_PUBLIC_ORIGIN=" + origin,
            "INTERNAL_API_URL=http://127.0.0.1:5000", "NEXTAUTH_URL=" + origin + "/internal/auth",
            "NEXTAUTH_SECRET=" + keys.NextAuth, "HYDRA_VAPID_PUBLIC_KEY=" + keys.PublicPush, "");
        // Phase 7.2 obtains the password separately from the protected administrator draft.
        var seed = JsonSerializer.Serialize(new
        {
            inputs.Database.CreateIfMissing, inputs.Administrator, inputs.Variants, shop.Email, shop.Zone, shop.Logo,
            Sender = mail?.Smtp.Enabled == true ? new { mail.Smtp.Sender, mail.Smtp.Name } : null
        }, Json);
        return new(backend.ToJsonString(Json), frontend, seed);
    }

    private static string Connection(ConfigurationReview.Database db)
    {
        var host = db.Host.Trim();
        var local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
        return new NpgsqlConnectionStringBuilder
        {
            Host = host, Port = int.Parse(db.Port), Database = db.DatabaseName, Username = db.Username,
            Password = db.Password, SslMode = local ? SslMode.Prefer : SslMode.VerifyFull
        }.ConnectionString;
    }

    private static object Mail(MailSettings? mail, int port) => new
    {
        IsEnabled = mail?.Enabled == true, Server = mail?.Enabled == true ? mail.Host : "",
        Port = mail?.Enabled == true ? int.Parse(mail.Port) : port,
        Security = mail?.Enabled == true ? mail.Security : port == 993 ? "SslOnConnect" : "StartTls",
        Username = mail?.Enabled == true ? mail.Username : "", Password = mail?.Enabled == true ? mail.Password : ""
    };

    private static object Payment(PaymentDraft? payment, string origin)
    {
        var paypal = payment?.Provider == "PayPal";
        var zarinpal = payment?.Provider == "Zarinpal";
        // An empty selector keeps skipped payment inactive without locking the dashboard.
        return new
        {
            Method = payment?.Method ?? "Online", Provider = payment?.Provider ?? "",
            PayPal = new { Mode = paypal ? payment!.Mode : "Sandbox", ClientId = paypal ? payment!.ClientId : "",
                ClientSecret = paypal ? payment!.ClientSecret : "", CallbackUrl = origin + "/payment/paypal/callback" },
            Zarinpal = new { MerchantId = zarinpal ? payment!.MerchantId : "",
                BaseUrl = zarinpal && payment!.ZarinpalMode == "Live" ? "https://payment.zarinpal.com/" : "https://sandbox.zarinpal.com/",
                CallbackUrl = origin + "/payment/zarinpal/callback" }
        };
    }
}
