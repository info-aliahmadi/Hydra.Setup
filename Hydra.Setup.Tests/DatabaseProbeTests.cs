using Hydra.Setup.Services;
using Xunit;

namespace Hydra.Setup.Tests;

public class DatabaseProbeTests
{
    [Theory]
    [InlineData("https://host", "5432", "shop", "user", "secret", "hostname")]
    [InlineData("one,two", "5432", "shop", "user", "secret", "hostname")]
    [InlineData("localhost", "0", "shop", "user", "secret", "port")]
    [InlineData("localhost", "65536", "shop", "user", "secret", "port")]
    [InlineData("localhost", "5432", "", "user", "secret", "database name")]
    [InlineData("localhost", "5432", "shop", "", "secret", "username")]
    [InlineData("localhost", "5432", "shop", "user", "", "password")]
    public async Task InvalidInputIsRejectedBeforeConnecting(string host, string port,
        string database, string user, string password, string expected)
    {
        var result = await new DatabaseProbe().TestAsync(host, port, database, user, password);
        Assert.False(result.Ready);
        Assert.Contains(expected, result.Value);
        Assert.DoesNotContain("secret", result.Value);
    }
}
