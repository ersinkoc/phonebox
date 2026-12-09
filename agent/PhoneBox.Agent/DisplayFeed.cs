using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The summary a desk display (a small ESP32 screen) reads: what needs the user, which agents run, how much quota is
/// left and a few PC numbers, in a few hundred bytes. It is built only from what the phone already gets (permission
/// cards, session rows, quota windows, the PC reading), cut down to short fields and whole numbers so it changes only
/// when something worth showing changes. Times are absolute (agent epoch milliseconds, with the frame's own "now" added
/// when it is sent), so a countdown never makes a frame differ from the one before. Never a command line, a path, a URL, a key or a token: a card's detail is the
/// same short text the phone shows, cut to <see cref="DetailMax"/> characters.
/// </summary>
public static class DisplayFeed
{
    public const int DetailMax = 120;
    private const int NameMax = 40;
    private const int MaxNeed = 3, MaxAgents = 8, MaxQuota = 6, MaxNotes = 3;

    /// <summary>A permission card or question waiting for an answer. Exp: when it expires, in the agent's epoch milliseconds.</summary>
    public sealed record Need(string Id, string Src, string Proj, string Tool, string Detail, string Kind, long Exp);

    /// <summary>One agent session. St: busy, wait (needs the user), idle, done or fail.</summary>
    public sealed record Agent(string Tool, string Proj, string St, long Since);

    /// <summary>The fullest window of one quota provider. Reset: when it resets, in epoch milliseconds (0 = unknown). Warn: 0 fine, 1 high, 2 nearly out or ahead of pace.</summary>
    public sealed record Quota(string P, string L, int Pct, long Reset, int Warn);

    /// <summary>A notification pushed to the agent (title and text only).</summary>
    public sealed record Note(long Seq, string T, string B);

    public static object Build(string host, IReadOnlyList<Approval> approvals, IReadOnlyList<AgentSession> sessions,
        IReadOnlyList<QuotaProvider> quotas, PcSnapshot? pc, IReadOnlyList<PanelEvent> events, DeskDisplayConfig? cfg = null)
    {
        cfg ??= new DeskDisplayConfig();
        DeskDisplayConfig.NormalizeScreens(cfg);
        var need = approvals.Take(MaxNeed).Select(a => new Need(Cut(a.Id, 64), Cut(a.Source, 16), Cut(a.Project, NameMax),
            Cut(a.Tool, NameMax), Cut(a.Detail, DetailMax), a.Kind, a.ExpiresAt)).ToList();

        // a row that waits for the user outranks one that works, which outranks an idle one; then the longest-lived status first
        var agents = sessions.OrderBy(s => Rank(s)).ThenBy(s => s.Since).Take(MaxAgents)
            .Select(s => new Agent(Cut(s.Tool, 16), Cut(s.Project, NameMax), StatusOf(s), s.Since)).ToList();

        return new
        {
            v = 1,
            host = Cut(host, NameMax),
            rot = DeskDisplayConfig.Degrees(cfg.Orientation),
            // what to show and how: the screens that are on, in order, with how long each stays (seconds)
            scr = cfg.Screens.Where(x => x.On).Select(x => new object[] { x.Id, x.Sec }).ToList(),
            smart = cfg.Smart ? 1 : 0,
            toast = cfg.Toasts ? 1 : 0,
            br = new[] { cfg.Brightness, cfg.IdleBrightness },
            need,
            agents,
            quota = quotas.Where(q => !cfg.HiddenQuota.Contains(q.Name)).Select(Fullest).Where(q => q is not null).Select(q => q!)
                .OrderByDescending(q => q.Pct).Take(MaxQuota).ToList(),
            pc = pc is null ? null : Pc(pc),
            notes = events.Where(e => e.Kind == "notify").TakeLast(MaxNotes).Select(ToNote).ToList(),
        };
    }

    private static int Rank(AgentSession s) => StatusOf(s) switch { "wait" => 0, "fail" => 1, "busy" => 2, "done" => 3, _ => 4 };

    /// <summary>The session's status in the display's five words; anything unknown reads as idle.</summary>
    internal static string StatusOf(AgentSession s) => s.Status switch
    {
        "waiting" => "wait",
        "busy" => "busy",
        "completed" => "done",
        "failed" => "fail",
        _ => s.WaitingFor is { Length: > 0 } ? "wait" : "idle",
    };

    internal static Quota? Fullest(QuotaProvider p)
    {
        if (p.Error is not null || p.Limits.Count == 0) return null;
        var l = p.Limits.MaxBy(x => x.Percent)!;
        var pct = (int)Math.Round(Math.Clamp(l.Percent, 0, 100));
        // ahead of pace by 10 points or more, or nearly out, is worth a look; 90 and over is urgent
        var warn = pct >= 90 || l.PaceOnTrack == false && l.DeltaPercent is >= 10 && pct >= 50 ? 2 : pct >= 75 ? 1 : 0;
        return new Quota(Cut(p.Name, 16), Cut(l.Label, 16), pct, l.ResetsAt ?? 0, warn);
    }

    /// <summary>Whole numbers only (a percentage, kB/s, a GB with one decimal) so an unchanged PC sends an unchanged frame.</summary>
    private static object Pc(PcSnapshot pc) => new
    {
        cpu = Pct(pc.Cpu),
        cpuT = Pct(pc.CpuTemp),
        ram = pc.RamTotalGb > 0 ? (int)Math.Round(pc.RamUsedGb / pc.RamTotalGb * 100) : 0,
        ramGb = Math.Round(pc.RamUsedGb, 1),
        gpu = Pct(pc.Gpu?.Util),
        gpuT = Pct(pc.Gpu?.Temp),
        vram = pc.Gpu is { VramUsed: { } u, VramTotal: > 0 and var t } ? (int)Math.Round(u / t * 100) : (int?)null,
        dn = (int)(pc.NetDownBps / 1000 / 50) * 50, // kB/s in steps of 50: a quiet link does not flicker
        up = (int)(pc.NetUpBps / 1000 / 50) * 50,
        disk = pc.Disks.Count > 0 && pc.Disks.Max(d => d.TotalGb) > 0 ? (int)Math.Round(pc.Disks.Max(d => d.TotalGb > 0 ? d.UsedGb / d.TotalGb * 100 : 0)) : (int?)null,
        upt = pc.UptimeSec,
    };

    private static int? Pct(double? v) => v is { } x ? (int)Math.Round(x) : null;

    private static Note ToNote(PanelEvent e)
    {
        string Field(string name) => e.Data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";
        var title = Field("title");
        var text = Field("text");
        return new Note(e.Seq, Cut(title.Length > 0 ? title : text, NameMax), Cut(title.Length > 0 ? text : "", DetailMax));
    }

    private static string Cut(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
