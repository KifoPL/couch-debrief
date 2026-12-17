using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

public class PlayerIdentityTests
{
    [ReplayFact]
    public async Task Finds_the_replay_owner()
    {
        var dir = Environment.GetEnvironmentVariable("RL_REPLAY_DIR")!;
        var me = File.ReadAllText(Path.Combine(dir, "parity", "me.txt")).Trim();
        // the first replay in the parity set has no PlayerName in its header, so this exercises the folder vote
        var id = await PlayerIdentity.FindAsync(Path.Combine(dir, "076E06D34199F502DA78C2AFBB7A743A.replay"));
        Assert.Equal(me, id);
    }
}
