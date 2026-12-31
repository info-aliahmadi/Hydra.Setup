using System.Net.Mail;

namespace Hydra.Setup.Services;

public sealed record ShopSettings(string Name = "", string Domain = "", string Email = "",
    string Language = "fa", string Currency = "IRT", string Zone = "Asia/Tehran", string? Logo = null);

public sealed class ShopDraft
{
    public static readonly Dictionary<string, string> Languages = new()
    {
        ["fa"] = "Persian", ["en"] = "English", ["ar"] = "Arabic"
    };
    public static readonly Dictionary<string, string> Currencies = new()
    {
        ["IRT"] = "Iranian toman", ["IRR"] = "Iranian rial", ["IQD"] = "Iraqi dinar",
        ["USD"] = "US dollar", ["EUR"] = "Euro"
    };
    public static readonly string[] Zones = TimeZoneInfo.GetSystemTimeZones()
        .Select(zone => TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var id) ? id : zone.Id)
        .Append("UTC").Append("Asia/Tehran").Distinct().Order().ToArray();

    // This preview serves a single installation and issues one setup session per process.
    public ShopSettings Current { get; private set; } = new();

    public async Task<Check> SaveAsync(IFormCollection form)
    {
        string Read(string key) => form[key].ToString().Trim();
        Check Invalid(string message) => new("Shop", message, false);
        var name = Read("Name");
        var domain = Read("Domain").ToLowerInvariant();
        var email = Read("Email");
        if (name.Length is 0 or > 100) return Invalid("Enter a shop name of up to 100 characters.");
        if (domain.Length > 253 || !domain.Contains('.') || domain.EndsWith('.') ||
            domain.Contains('_') || Uri.CheckHostName(domain) != UriHostNameType.Dns)
            return Invalid("Enter a domain such as shop.example.com without a protocol or path.");
        if (email.Length > 254 || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            return Invalid("Enter a valid contact email.");
        if (!Languages.ContainsKey(Read("Language")) || !Currencies.ContainsKey(Read("Currency")) ||
            !Zones.Contains(Read("Zone"))) return Invalid("Choose a listed language, currency and time zone.");

        var logo = Read("RemoveLogo") == "yes" ? null : Current.Logo;
        if (form.Files.GetFile("Logo") is { Length: > 0 } file)
        {
            if (file.Length > 1048576) return Invalid("Choose a logo up to 1 MB.");
            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            var bytes = stream.ToArray();
            var mime = bytes.AsSpan().StartsWith(new byte[] {137,80,78,71,13,10,26,10}) ? "image/png" :
                bytes.AsSpan().StartsWith(new byte[] {255,216,255}) ? "image/jpeg" : null;
            if (mime == null) return Invalid("Choose a PNG or JPEG logo.");
            logo = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        }

        Current = new(name, domain, email, Read("Language"), Read("Currency"), Read("Zone"), logo);
        return new("Shop", "Shop configuration saved for this preview.", true);
    }
}
