using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// The FPS widget's game session (graph, play time, summary) and the CS2 live match widget.
public sealed class GameSessionAndCs2Tests
{
    private static FpsReading R(double fps, double low) => new("cs2", fps, 1000 / fps, low);

    [Fact]
    public void ASessionSamplesOnceASecondAndEndsWithASummary()
    {
        var s = new GameSessionTracker();
        s.Observe(R(300, 150), 10_000, startedAt: 4_000);
        s.Observe(R(999, 999), 10_500, 4_000);          // the same second: not sampled
        s.Observe(R(200, 100), 11_000, 4_000);
        Assert.Equal([300, 200], s.History);
        Assert.Equal(7_000, s.PlayMs(11_000));            // from the process start
        s.Observe(null, 20_000, null);                   // alt-tab: not over yet
        Assert.Null(s.Last);
        s.Observe(null, 11_000 + GameSessionTracker.GoneMs + 1, null);
        Assert.Equal(new GameSessionSummary("cs2", 7_000, 250, 125, 11_000), s.Last);
        Assert.Null(s.PlayMs(30_000));
        Assert.Empty(s.History);
    }

    [Fact]
    public void TheGraphKeepsTheLastMinute()
    {
        var s = new GameSessionTracker();
        for (int i = 0; i < 90; i++) s.Observe(R(100 + i, 50), 1_000L * i, 0);
        Assert.Equal(GameSessionTracker.HistorySize, s.History.Count);
        Assert.Equal(189, s.History[^1]);
    }

    [Fact]
    public void Cs2StateIsParsed()
    {
        using var doc = JsonDocument.Parse("""
            {
              "provider": {"steamid": "76561190000000001"},
              "map": {"mode": "competitive", "name": "de_mirage", "phase": "live", "round": 7,
                      "team_ct": {"score": 4}, "team_t": {"score": 3}},
              "round": {"phase": "live", "bomb": "planted"},
              "player": {"steamid": "76561190000000001", "name": "me", "team": "CT",
                "state": {"health": 64, "armor": 100, "helmet": true, "money": 3150, "round_kills": 2, "round_killhs": 1},
                "match_stats": {"kills": 11, "assists": 3, "deaths": 6, "mvps": 2},
                "weapons": {"weapon_0": {"name": "weapon_knife", "state": "holstered"},
                            "weapon_1": {"name": "weapon_ak47", "state": "active", "ammo_clip": 21, "ammo_clip_max": 30, "ammo_reserve": 90}}},
              "auth": {"token": "x"}
            }
            """);
        var s = Cs2GameState.Parse(doc.RootElement, 123);
        Assert.Equal(("de_mirage", "competitive", 7, 4, 3), (s.Map, s.Mode, s.Round, s.ScoreCt, s.ScoreT));
        Assert.Equal(("planted", "CT", false), (s.Bomb, s.Team, s.Spectating));
        Assert.Equal((64, 100, true, 3150), (s.Health, s.Armor, s.Helmet, s.Money));
        Assert.Equal((11, 3, 6, 2, 2, 1), (s.Kills, s.Assists, s.Deaths, s.Mvps, s.RoundKills, s.RoundHeadshots));
        Assert.Equal(new Cs2Weapon("ak47", 21, 30, 90), s.Weapon);
    }

    [Fact]
    public void Cs2SpectatingAndMenusDoNotBreak()
    {
        using var spect = JsonDocument.Parse("""{"provider":{"steamid":"1"},"player":{"steamid":"2","name":"mate","team":"T","state":{"health":30}}}""");
        Assert.True(Cs2GameState.Parse(spect.RootElement, 0).Spectating);
        using var menu = JsonDocument.Parse("""{"provider":{"steamid":"1"},"player":{"steamid":"1","activity":"menu"}}""");
        var m = Cs2GameState.Parse(menu.RootElement, 0);
        Assert.Null(m.Map);
        Assert.Null(m.Team);
    }

    [Fact]
    public void Cs2ConfigPointsAtThisAgentWithItsToken()
    {
        var cfg = Cs2GameState.CfgText(8765, "ABC123");
        Assert.Contains("\"uri\"       \"http://127.0.0.1:8765/api/cs2/gsi\"", cfg);
        Assert.Contains("\"token\" \"ABC123\"", cfg);
        Assert.Contains("\"player_state\"       \"1\"", cfg);
        var folder = Cs2GameState.CfgFolder([@"C:\Steam\steamapps\common"], d => d.EndsWith(@"csgo\cfg"));
        Assert.Equal(@"C:\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg", folder);
        Assert.Null(Cs2GameState.CfgFolder([@"C:\Steam\steamapps\common"], _ => false));
    }

    [Fact]
    public void ThePhoneReadsTheMatchButOnlyCs2OnThisComputerPostsIt()
    {
        Assert.True(Lan.AllowedOverLan("/api/cs2"));
        Assert.False(Lan.AllowedOverLan("/api/cs2/gsi"));
        Assert.False(UsbLink.Allowed("POST", "/api/cs2/gsi"));
    }
}
