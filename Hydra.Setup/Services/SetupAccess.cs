using System.Security.Cryptography;
using System.Text;

namespace Hydra.Setup.Services;

public sealed class SetupAccess(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly object sync = new();
    private byte[]? codeHash;
    private string? session;
    private DateTimeOffset expires;
    private int attempts;

    public string Issue()
    {
        lock (sync)
        {
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
            codeHash = SHA256.HashData(Encoding.UTF8.GetBytes(code));
            session = null;
            attempts = 5;
            expires = clock.GetUtcNow().AddMinutes(15);
            return code;
        }
    }

    public string? Redeem(string input)
    {
        lock (sync)
        {
            if (codeHash is null || clock.GetUtcNow() >= expires || attempts <= 0) return null;
            attempts--;
            var provided = SHA256.HashData(Encoding.UTF8.GetBytes(input.Trim().ToUpperInvariant()));
            if (!CryptographicOperations.FixedTimeEquals(codeHash, provided)) return null;
            codeHash = null;
            expires = clock.GetUtcNow() + Lifetime;
            return session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        }
    }

    public void Revoke()
    {
        lock (sync)
        {
            session = null;
            codeHash = null;
            attempts = 0;
        }
    }

    public bool Allows(string? token)
    {
        lock (sync)
            return session != null && session == token && clock.GetUtcNow() < expires;
    }
}
