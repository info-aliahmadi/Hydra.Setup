using System.Runtime.InteropServices;

namespace Hydra.Setup.Services;

public sealed record Check(string Name, string Value, bool Ready);

public sealed class SystemChecks
{
    public IEnumerable<Check> Run()
    {
        yield return new("Operating system", RuntimeInformation.OSDescription,
            OperatingSystem.IsLinux() || OperatingSystem.IsWindows());
        yield return new("Architecture", RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.OSArchitecture == Architecture.X64);
        yield return new("Setup runtime", RuntimeInformation.FrameworkDescription, Environment.Version.Major >= 10);
        yield return CheckTemporaryStorage();
    }

    private static Check CheckTemporaryStorage()
    {
        try
        {
            using var file = new FileStream(Path.GetTempPath() + Path.GetRandomFileName(),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
            return new("Temporary storage", "Writable", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new("Temporary storage", "Check write permissions", false);
        }
    }
}
