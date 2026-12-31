using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Hydra.Setup.Services.Initialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Hydra.Setup.Tests;

public class LockdownTests
{
    [Fact]
    public async Task ConfirmedInstallationClosesEveryRouteAndCannotBeReopened()
    {
        var directory = Directory.CreateTempSubdirectory("hydra-finish-");
        var attempt = Guid.NewGuid();
        var journal = new InstallationJournal(directory.FullName);
        journal.Save(new(Guid.NewGuid(), new(
            """{"CoreOrigin":{"Url":"https://shop.example.org"},"GeneralSetting":{"ShopSetting":{"Domain":"shop.example.org","DefaultLanguage":"English"}},"WebPush":{"PublicKey":"test"}}""",
            "private-frontend", "private-seed"),attempt,7,"Initialized"));

        // Simulate only the two deployment services. Exercise the real wizard process and HTTP gate.
        await using var services = WebApplication.CreateBuilder().Build();
        services.MapGet("/internal/ready", () => Results.NoContent());
        services.MapGet("/", () => Results.Content("<html/>","text/html"));
        services.MapGet("/login", () => Results.Content("<html/>","text/html"));
        services.Urls.Add("http://127.0.0.1:0");
        await services.StartAsync();
        var port = new Uri(services.Urls.Single()).Port;
        using var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var wizard = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, ArgumentList = { "Hydra.Setup.dll", "--SetupPort=" + wizard,
                "--Setup:StateDirectory=" + directory.FullName, "--Setup:BackendPort=" + port,
                "--Setup:FrontendPort=" + port }
        };
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = deadline.Token;
        try
        {
            string? code = null;
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (line.StartsWith("Installation code")) code = line.Split(": ").Last();
                if (line.Contains("Now listening")) break;
            }
            var output = process.StandardOutput.ReadToEndAsync(ct);
            Assert.NotNull(code);
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { BaseAddress = new Uri($"http://localhost:{wizard}") };
            async Task<string> Token(string path)
            {
                var page = await client.GetStringAsync(path,ct);
                return Regex.Match(page,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            }
            var login = await client.PostAsync("/install/unlock",new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["code"]=code, ["__RequestVerificationToken"]=await Token("/install/")
            }),ct);
            Assert.Equal(HttpStatusCode.Found,login.StatusCode);
            var form = new Dictionary<string,string>
            {
                ["attempt"]=attempt.ToString(), ["__RequestVerificationToken"]=await Token("/install/completion")
            };
            var rejected = await client.PostAsync("/install/complete",new FormUrlEncodedContent(form),ct);
            Assert.Equal(HttpStatusCode.BadRequest,rejected.StatusCode);
            Assert.False(journal.Locked);
            form["confirm"]="yes";
            var result = await client.PostAsync("/install/complete",new FormUrlEncodedContent(form),ct);
            Assert.Equal("/installation-complete",result.Headers.Location?.OriginalString);
            foreach (var path in new[]{"/install/","/install/progress","/install/setup.css","/install/complete"})
                Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path,ct)).StatusCode);
            var receipt = await client.GetStringAsync("/installation-complete",ct);
            Assert.Contains("https://shop.example.org/dashboard",receipt);
            Assert.DoesNotContain("private-",receipt);
            await process.WaitForExitAsync(ct);
            await output;
            using var restarted = Process.Start(start)!;
            var text = await restarted.StandardOutput.ReadToEndAsync(ct);
            await restarted.WaitForExitAsync(ct);
            Assert.Contains("Setup is locked",text);
            Assert.DoesNotContain("Installation code",text);
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
            await services.StopAsync();
            directory.Delete(true);
        }
    }
}
