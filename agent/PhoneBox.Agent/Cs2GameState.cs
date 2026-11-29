using System.Security.Cryptography;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed record Cs2Weapon(string Name, int? Clip, int? ClipMax, int? Reserve);

public sealed record Cs2Snapshot(
    string? Map, string? Mode, string? Phase, int Round, int ScoreCt, int ScoreT,
    string? RoundPhase, string? Bomb, string? Team, bool Spectating, string? Player,
    int Health, int Armor, bool Helmet, int Money, int RoundKills, int RoundHeadshots,
    int Kills, int Assists, int Deaths, int Mvps, Cs2Weapon? Weapon, long At);

/// <summary>
/// CS2 live match widget, fed by Valve's own Game State Integration: CS2 posts the match state to this agent
/// (http://127.0.0.1:port/api/cs2/gsi) as described by a gamestate_integration_*.cfg in the game's cfg folder. The agent
/// writes that file itself, with a token only it knows, once the widget is on an enabled page; CS2 reads it at start.
/// Nothing is sent anywhere else, and it is the official, anti-cheat-safe feed (the same one tournament overlays use).
/// </summary>
public sealed class Cs2GameState(ConfigStore config, SteamLibrary steam, AgentEndpoint endpoint, ILogger<Cs2GameState> log)
{
    internal const string CfgName = "gamestate_integration_phonebox.cfg";
    internal const long FreshMs = 60_000;
    private volatile Cs2Snapshot? _snap;
    private string? _token;
    private long _setupAt = long.MinValue / 2;
    private string? _setupError;

    public bool Wanted() => config.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == "cs2");

    /// <summary>The latest state, or null when CS2 has not posted for a minute (not running, or not restarted yet).</summary>
    public object View()
    {
        EnsureSetup();
        var s = _snap;
        var fresh = s is not null && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - s.At < FreshMs;
        return new { state = fresh ? s : null, setup = _setupError };
    }

    private string Token()
    {
        if (_token is not null) return _token;
        var file = Path.Combine(AppPaths.ConfigDir, "cs2-gsi-token");
        try
        {
            if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: >= 32 } saved) return _token = saved;
            var fresh = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            Directory.CreateDirectory(AppPaths.ConfigDir);
            File.WriteAllText(file, fresh);
            return _token = fresh;
        }
        catch { return _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)); }
    }

    /// <summary>The cfg CS2 reads: where to post, the token, and which parts of the state to send.</summary>
    internal static string CfgText(int port, string token) => $$"""
        "PhoneBox"
        {
            "uri"       "http://127.0.0.1:{{port}}/api/cs2/gsi"
            "timeout"   "1.0"
            "buffer"    "0.1"
            "throttle"  "0.25"
            "heartbeat" "10.0"
            "auth"
            {
                "token" "{{token}}"
            }
            "data"
            {
                "provider"           "1"
                "map"                "1"
                "round"              "1"
                "player_id"          "1"
                "player_state"       "1"
                "player_weapons"     "1"
                "player_match_stats" "1"
            }
        }
        """;

    /// <summary>The cfg folder of a CS2 install under one of Steam's game folders, or null.</summary>
    internal static string? CfgFolder(IEnumerable<string> steamCommonFolders, Func<string, bool> exists) =>
        steamCommonFolders.Select(f => Path.Combine(f, "Counter-Strike Global Offensive", "game", "csgo", "cfg")).FirstOrDefault(exists);

    /// <summary>Writes (or refreshes) the cfg once a minute at most, only while the widget is on an enabled page.</summary>
    private void EnsureSetup()
    {
        if (!Wanted() || Environment.TickCount64 - _setupAt < 60_000) return;
        _setupAt = Environment.TickCount64;
        try
        {
            var folder = CfgFolder(steam.GameFolders(), Directory.Exists);
            if (folder is null) { _setupError = "CS2 was not found in the Steam library"; return; }
            var path = Path.Combine(folder, CfgName);
            var text = CfgText(endpoint.Port, Token());
            if (!File.Exists(path) || File.ReadAllText(path) != text)
            {
                File.WriteAllText(path, text);
                log.LogInformation("cs2: game state integration set up in {Path} (restart CS2 once)", path);
            }
            _setupError = null;
        }
        catch (Exception ex) { _setupError = "Could not write the CS2 config: " + ex.Message; }
    }

    /// <summary>A post from CS2: accepted only with this agent's token.</summary>
    public bool Accept(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return false;
        var token = body.TryGetProperty("auth", out var auth) && auth.ValueKind == JsonValueKind.Object ? Str(auth, "token") : null;
        if (token is null || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(token), System.Text.Encoding.UTF8.GetBytes(Token())))
            return false;
        _snap = Parse(body, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        return true;
    }

    internal static Cs2Snapshot Parse(JsonElement b, long at)
    {
        var map = Obj(b, "map");
        var round = Obj(b, "round");
        var player = Obj(b, "player");
        var state = player is { } p ? Obj(p, "state") : null;
        var stats = player is { } p2 ? Obj(p2, "match_stats") : null;
        var provider = Obj(b, "provider");
        var me = provider is { } pr ? Str(pr, "steamid") : null;
        var spectating = player is { } p3 && me is not null && Str(p3, "steamid") is { } sid && sid != me;
        Cs2Weapon? weapon = null;
        if (player is { } p4 && Obj(p4, "weapons") is { } weapons)
            foreach (var w in weapons.EnumerateObject())
                if (w.Value.ValueKind == JsonValueKind.Object && Str(w.Value, "state") == "active")
                {
                    var name = (Str(w.Value, "name") ?? "").Replace("weapon_", "");
                    weapon = new Cs2Weapon(name, IntOrNull(w.Value, "ammo_clip"), IntOrNull(w.Value, "ammo_clip_max"), IntOrNull(w.Value, "ammo_reserve"));
                }
        return new Cs2Snapshot(
            map is { } m ? Str(m, "name") : null, map is { } m2 ? Str(m2, "mode") : null, map is { } m3 ? Str(m3, "phase") : null,
            map is { } m4 ? Int(m4, "round") : 0,
            map is { } m5 && Obj(m5, "team_ct") is { } ct ? Int(ct, "score") : 0,
            map is { } m6 && Obj(m6, "team_t") is { } t ? Int(t, "score") : 0,
            round is { } r ? Str(r, "phase") : null, round is { } r2 ? Str(r2, "bomb") : null,
            player is { } p5 ? Str(p5, "team") : null, spectating, player is { } p6 ? Str(p6, "name") : null,
            state is { } s ? Int(s, "health") : 0, state is { } s2 ? Int(s2, "armor") : 0, state is { } s3 && Bool(s3, "helmet"),
            state is { } s4 ? Int(s4, "money") : 0, state is { } s5 ? Int(s5, "round_kills") : 0, state is { } s6 ? Int(s6, "round_killhs") : 0,
            stats is { } st ? Int(st, "kills") : 0, stats is { } st2 ? Int(st2, "assists") : 0, stats is { } st3 ? Int(st3, "deaths") : 0,
            stats is { } st4 ? Int(st4, "mvps") : 0, weapon, at);
    }

    private static JsonElement? Obj(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
    private static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int? IntOrNull(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
    private static int Int(JsonElement e, string p) => IntOrNull(e, p) ?? 0;
    private static bool Bool(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
}
