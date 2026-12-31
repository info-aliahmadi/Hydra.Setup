using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace Hydra.Setup.Services.Generation;

// Only this allowlist is safe to display. Never serialize production files into a browser response.
public sealed record ConfigurationPreview(string Origin, string Currency, string? Provider);

public sealed class ConfigurationStage(IMemoryCache cache, IDataProtectionProvider protection,
    ConfigurationReview review, SystemChecks checks)
{
    private sealed record Package(SigningKeys Keys, ProductionFiles Files, string OwnerRevision);
    private static readonly object GenerationLock = new();

    private IDataProtector Protector(string session) => protection.CreateProtector("Hydra.Setup.Production.v1", session);

    private Package? Read(string session) =>
        cache.Get<byte[]>(("production", session)) is { } bytes
            ? JsonSerializer.Deserialize<Package>(Protector(session).Unprotect(bytes)) : null;

    private InstallationInputs? Ready(string session) =>
        !review.Skipped(session, "requirements") && checks.Run().Any(check => !check.Ready)
            ? null : review.Capture(session);

    // The password is deliberately absent from the files. A re-saved owner still invalidates confirmation.
    private string OwnerRevision() => cache.Get<string>("administrator.saved") is { } ciphertext
        ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ciphertext)))
        : "";

    public bool Generate(string session)
    {
        lock (GenerationLock)
        {
            if (Ready(session) is not { } inputs) return false;
            // Keep signing keys stable when correcting a draft or retrying within this session.
            var keys = Read(session)?.Keys ?? SigningKeys.Create();
            var package = new Package(keys, ProductionConfiguration.Render(inputs, keys), OwnerRevision());
            var protectedBytes = Protector(session).Protect(JsonSerializer.SerializeToUtf8Bytes(package));
            cache.Set(("production", session), protectedBytes, SetupAccess.Lifetime);
            return true;
        }
    }

    // Rebuild from current validated drafts before handing any file to an installation step.
    internal ProductionFiles? Current(string session)
    {
        var saved = Read(session);
        return saved != null && saved.OwnerRevision == OwnerRevision() && Ready(session) is { } inputs &&
            ProductionConfiguration.Render(inputs, saved.Keys) == saved.Files ? saved.Files : null;
    }

    // The form revision binds confirmation to the exact package shown on the review page.
    internal (Guid Id, ProductionFiles Files)? Confirm(string session, string revision)
    {
        lock (GenerationLock)
        {
            if (Revision(session) != revision || Current(session) is not { } files) return null;
            return (Read(session)!.Keys.InstallationId, files);
        }
    }

    public string Revision(string session) =>
        cache.Get<byte[]>(("production", session)) is { } bytes
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) : "";

    public ConfigurationPreview? Preview(string session)
    {
        if (Current(session) is not { } files) return null;
        using var json = JsonDocument.Parse(files.Backend);
        var root = json.RootElement;
        return new(root.GetProperty("CoreOrigin").GetProperty("Url").GetString()!,
            root.GetProperty("GeneralSetting").GetProperty("ShopSetting").GetProperty("DefaultCurrency").GetString()!,
            root.GetProperty("Authentication").GetProperty("Payment").GetProperty("Provider").GetString());
    }
}
