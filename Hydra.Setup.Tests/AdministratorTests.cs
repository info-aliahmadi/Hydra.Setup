using Hydra.Setup.Services;
using Xunit;

namespace Hydra.Setup.Tests;

public class AdministratorTests
{
    [Theory]
    [InlineData("Owner", "owner@example.com", "", true)]
    [InlineData("مالک", "owner+shop@example.com", "+989123456789", true)]
    [InlineData(" ", "owner@example.com", "", false)]
    [InlineData("Owner", "invalid", "", false)]
    [InlineData("Owner", "name!@example.com", "", false)]
    [InlineData("Owner", "owner@example.com", "12abc", false)]
    public void ChecksIdentityFields(string name, string email, string phone, bool valid)
    {
        var result = Administrator.Validate(name, email, phone, "example only", "example only");
        Assert.Equal(valid, result.Ready);
    }

    [Theory]
    [InlineData("short", "short")]
    [InlineData("            ", "            ")]
    [InlineData("example only", "EXAMPLE ONLY")]
    public void RejectsInvalidPasswordsWithoutEchoingThem(string password, string confirmation)
    {
        var result = Administrator.Validate("Owner", "owner@example.com", "", password, confirmation);
        Assert.False(result.Ready);
        Assert.DoesNotContain(password, result.Value);
    }
}
