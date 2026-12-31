using System.Diagnostics;
using System.Text.Json;
using Hydra.Setup.Services.Generation;
using Microsoft.AspNetCore.DataProtection;

namespace Hydra.Setup.Services.Initialization;

internal interface IDatabaseWorker
{
    Task<int> ExecuteAsync(Guid installationId, ProductionFiles files, string password, Action<string> report);
}

internal sealed class DatabaseWorker(IWebHostEnvironment host, IConfiguration config) : IDatabaseWorker
{
    public async Task<int> ExecuteAsync(Guid installationId, ProductionFiles files, string password, Action<string> report)
    {
        // The release supplies a trusted backend location. Browser input never controls the executable.
        var backend = Path.GetFullPath(config["Setup:BackendDirectory"] ??
            (host.IsDevelopment() ? "../../clothingshop.backend/Hydra.Web/bin/Debug/net10.0" : "../backend"),
            host.ContentRootPath);
        var dll = Path.Combine(backend, "Hydra.Web.dll");
        if (!File.Exists(dll)) return 18;
        // Self-contained Linux releases run without a machine-wide .NET installation.
        var executable = Path.Combine(backend, OperatingSystem.IsWindows() ? "Hydra.Web.exe" : "Hydra.Web");
        var useHost = File.Exists(executable);
        var start = new ProcessStartInfo(useHost ? executable : "dotnet")
        {
            WorkingDirectory = backend, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        if (useHost && OperatingSystem.IsLinux() && (File.GetUnixFileMode(executable) &
            (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0) return 18;
        if (!useHost) start.ArgumentList.Add(dll);
        start.ArgumentList.Add("--initialize-database");

        // Preserve the deployment package before any persistent writes, without the administrator password.
        await SavePackage(installationId, files);
        using var worker = Process.Start(start) ?? throw new InvalidOperationException();
        var output = ReadProgress(worker.StandardOutput, report);
        var errors = worker.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            await JsonSerializer.SerializeAsync(worker.StandardInput.BaseStream,
                new { InstallationId = installationId, files.Backend, files.Seed, Password = password });
        }
        finally { worker.StandardInput.Close(); }

        // Completion belongs to the installer even when the browser disconnects.
        await worker.WaitForExitAsync();
        await Task.WhenAll(output, errors);
        return worker.ExitCode;
    }

    private static async Task ReadProgress(StreamReader reader, Action<string> report)
    {
        const string prefix = "HYDRA_STEP:";
        while (await reader.ReadLineAsync() is { } line)
            if (line.StartsWith(prefix, StringComparison.Ordinal))
                report(line[prefix.Length..]);
    }

    private static async Task SavePackage(Guid id, ProductionFiles files)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(profile)) throw new InvalidOperationException();
        var path = Path.Combine(profile, "Hydra", "Installations", id.ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var protector = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(path, "keys")))
            .CreateProtector("Hydra.Installation.Package.v1", id.ToString("N"));
        // Keep earlier packages intact if a retry follows an interrupted response or an edited target.
        var payload = JsonSerializer.SerializeToUtf8Bytes(files);
        var revision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        var destination = Path.Combine(path, revision + ".protected");
        if (File.Exists(destination))
        {
            if (!protector.Unprotect(await File.ReadAllBytesAsync(destination)).AsSpan().SequenceEqual(payload))
                throw new InvalidOperationException();
            return;
        }
        var content = protector.Protect(payload);
        var temporary = Path.Combine(path, Guid.NewGuid().ToString("N") + ".tmp");
        await File.WriteAllBytesAsync(temporary, content);
        File.Move(temporary, destination);
    }
}
