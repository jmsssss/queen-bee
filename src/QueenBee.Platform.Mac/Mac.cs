namespace QueenBee.Drivers;

public sealed class Mac : IHostPlatform
{
    public bool Windows => false;
    public async Task<Dictionary<string, string>> Inspect(CancellationToken ct)
    {
        var identities = await Child.Check("security", ct, "find-identity", "-v", "-p", "codesigning");
        return new()
        {
            ["xcode"] = await Child.Check("xcodebuild", ct, "-version"),
            ["developerDir"] = await Child.Check("xcode-select", ct, "-p"),
            ["appleDevelopmentIdentities"] = identities == "UNAVAILABLE" ? identities : identities.Split('\n').Count(x => x.Contains("Apple Development:")).ToString(),
            ["wdaSigning"] = "NOT_VERIFIED"
        };
    }
}
