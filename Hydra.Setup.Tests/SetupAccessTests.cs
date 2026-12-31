using Hydra.Setup.Services;
using Xunit;

namespace Hydra.Setup.Tests;

public class SetupAccessTests
{
    private sealed class Clock : TimeProvider
    {
        public int Minutes { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMinutes(Minutes);
    }

    [Fact]
    public void OnlyOneConcurrentRedemptionSucceeds()
    {
        var access = new SetupAccess(TimeProvider.System);
        var code = access.Issue();
        var tokens = Enumerable.Range(0, 10).AsParallel().Select(_ => access.Redeem(code)).ToArray();
        Assert.True(access.Allows(Assert.Single(tokens.OfType<string>())));
        Assert.False(access.Allows(null));
    }

    [Fact]
    public void FiveFailuresLockOutTheCode()
    {
        var access = new SetupAccess(TimeProvider.System);
        var code = access.Issue();
        for (var i = 0; i < 5; i++) Assert.Null(access.Redeem("wrong"));
        Assert.Null(access.Redeem(code));
    }

    [Fact]
    public void CodeExpiresAfterFifteenMinutes()
    {
        var clock = new Clock();
        var access = new SetupAccess(clock);
        var code = access.Issue();
        clock.Minutes = 15;
        Assert.Null(access.Redeem(code));
    }

    [Fact]
    public void SessionExpiresThirtyMinutesAfterRedemption()
    {
        var clock = new Clock();
        var access = new SetupAccess(clock);
        var code = access.Issue();
        clock.Minutes = 10;
        var token = access.Redeem(code);
        clock.Minutes = 39;
        Assert.True(access.Allows(token));
        clock.Minutes = 40;
        Assert.False(access.Allows(token));
    }
}
