using QueenBee.Contracts;
using QueenBee.Drivers;
using Xunit;
namespace QueenBee.Tests;

public partial class Suite
{
    [Theory]
    [InlineData("usb")]
    [InlineData("reboot")]
    [InlineData("tunnel")]
    public async Task SimulatedRecoveryHoldsLeaseAndReopens(string scenario)
    {
        using var sim = new Offline();
        var phone = Phone(1);
        var progress = new List<string>();
        var result = await sim.Agent.Recover(["recover", "--device", phone.Id, "--case", scenario, "--seconds", "10"], default, async msg =>
        {
            progress.Add(msg.Message);
            Assert.Equal(100, msg.Code);
            switch (msg.Message)
            {
                case "LIVE_SESSION":
                    Assert.Single(sim.W3C.Sessions); Assert.Empty(sim.W3C.Closed);
                    await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("session", "--device", phone.Id));
                    sim.Usb.Rows = scenario == "tunnel" ? [phone with { Tunnel = false, TunnelKey = null }] : [Phone(2)];
                    break;
                case "OFFLINE":
                case "TUNNEL_LOST":
                    sim.Usb.Rows = [phone with { Paired = false, Ios = "?", Model = "?" }]; break;
                case "PAIR_OR_UNLOCK":
                    sim.Usb.Rows = [phone]; break;
                case "WAIT_NEW_TUNNEL":
                    sim.Usb.Rows = [phone with { TunnelKey = "recreated", UsbId = scenario == "tunnel" ? 1 : 17 }]; break;
            }
        });
        Assert.Equal(0, result.Code);
        Assert.Contains("WAIT_NEW_TUNNEL", progress);
        Assert.Equal(2, sim.W3C.Closed.Distinct().Count());
        Assert.Empty(sim.W3C.Clicks);
        Assert.NotEqual(result.Data!["session"]!.ToString(), result.Data["oldSession"]!.ToString());
        Assert.True(result.Data["epoch"]!.GetValue<long>() > result.Data["oldEpoch"]!.GetValue<long>());
    }
    [Fact]
    public async Task SimulatedRecoveryTimeoutIsNotSuccess()
    {
        using var sim = new Offline();
        var result = await sim.Call("recover", "--device", Phone(1).Id, "--seconds", "1");
        Assert.Equal(3, result.Code); Assert.Single(sim.W3C.Closed);
        await sim.Call("session", "--device", Phone(1).Id);
    }
    [Fact]
    public async Task SimulatedPreflightRejectsMissingApps()
    {
        using var sim = new Offline();
        foreach (var bad in new[]{Phone(1) with{FixtureInstalled=false},Phone(1) with{WdaInstalled=false},
            Phone(1) with{DeveloperMode=null},Phone(1) with{Issue="STALE_OR_WIRELESS_TUNNEL"}})
        {
            sim.Usb.Rows = [bad]; await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("session", "--device", bad.Id));
        }
        Assert.Empty(sim.W3C.Sessions);
    }
}
