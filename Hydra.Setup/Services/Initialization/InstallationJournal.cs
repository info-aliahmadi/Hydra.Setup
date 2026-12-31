using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hydra.Setup.Services.Generation;
using Microsoft.AspNetCore.DataProtection;

namespace Hydra.Setup.Services.Initialization;

// Protected server state only. Never pass the package or administrator credentials to the browser.
internal sealed record Checkpoint(Guid Id, ProductionFiles Files, Guid Attempt, int Step, string? Result);

internal sealed class InstallationJournal
{
    private readonly string directory;
    private readonly IDataProtector protector;
    private string StateFile => Path.Combine(directory, "current.protected");

    public InstallationJournal(IConfiguration config, IWebHostEnvironment host)
        : this(config["Setup:StateDirectory"] ?? DefaultPath(host.ContentRootPath)) { }

    internal InstallationJournal(string path)
    {
        directory = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        protector = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "keys")))
            .CreateProtector("Hydra.Setup.Recovery.v1");
    }

    private static string DefaultPath(string root)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(profile)) throw new InvalidOperationException("Configure Setup:StateDirectory.");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)))[..20];
        return Path.Combine(profile, "Hydra", "Setup", key);
    }

    // The OS releases this handle on process exit. The database additionally locks the target.
    internal FileStream? TryAcquire()
    {
        try { return File.Open(Path.Combine(directory, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    internal Checkpoint? Read()
    {
        if (Locked || !File.Exists(StateFile)) return null;
        using var file = new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        return JsonSerializer.Deserialize<Checkpoint>(protector.Unprotect(bytes.ToArray()))
            ?? throw new InvalidDataException();
    }

    private string Marker => Path.Combine(directory, "installed.json");

    // The marker is deliberately separate from drafts and encrypted checkpoints. Even an unreadable
    // marker must prevent the installer from being reopened by a restart.
    internal bool Locked => File.Exists(Marker);

    internal void Seal(Guid id)
    {
        var temporary = Path.Combine(directory, "installed.tmp");
        using (var file = File.Open(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, new
            {
                InstallationId = id, CompletedUtc = DateTimeOffset.UtcNow,
                Version = typeof(InstallationJournal).Assembly.GetName().Version?.ToString()
            });
            file.Flush(true);
        }
        File.Move(temporary, Marker);
    }

    internal void Clear() => File.Delete(StateFile);

    internal void Save(Checkpoint state)
    {
        if (Locked) throw new InvalidOperationException();
        // Flush a complete replacement before the atomic rename. A crash leaves the previous version readable.
        var temp = Path.Combine(directory, "pending.protected");
        using (var file = File.Open(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(protector.Protect(JsonSerializer.SerializeToUtf8Bytes(state)));
            file.Flush(true);
        }
        File.Move(temp, StateFile, true);
    }
}
