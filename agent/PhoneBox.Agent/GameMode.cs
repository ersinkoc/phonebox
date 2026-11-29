using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed record GameModeState(bool Active, string? Plan, string? PreviousPlan, IReadOnlyList<string> Closed, string? Error);

/// <summary>
/// The Game mode button: one tap switches Windows to the fastest power plan (Ultimate, else High performance), politely
/// closes the apps listed in the widget (none unless the user lists them; a window close, never a kill) and turns the
/// phone to the widget's page. A second tap puts the previous power plan back and, when set, turns to the "back" page.
/// Windows Focus / Do Not Disturb has no supported API for programs, so it is left alone.
/// </summary>
public sealed partial class GameMode(ConfigStore config, PushStore push, ILogger<GameMode> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private GameModeState _state = new(false, null, null, [], null);

    public GameModeState State() => _state;

    private WidgetConfig? Widget() => config.Get().Widgets(enabledPagesOnly: true).FirstOrDefault(w => w.Type == "game-mode");

    /// <summary>Process names from the widget's "close" option ("Chrome, OneDrive.exe"); the agent itself never.</summary>
    internal static List<string> CloseList(string? option) =>
        (option ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n)
            .Where(n => n.Length is > 0 and <= 64 && ProcessName().IsMatch(n)
                        && !n.Equals("PhoneBoxAgent", StringComparison.OrdinalIgnoreCase)
                        && !n.Equals("explorer", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();

    [GeneratedRegex(@"\A[A-Za-z0-9 ._()-]+\z")] private static partial Regex ProcessName();
    [GeneratedRegex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\(([^)]*)\)")] private static partial Regex PlanLine();

    /// <summary>powercfg /list: (guid, name) pairs, and the active one (marked with *).</summary>
    internal static (List<(string Id, string Name)> Plans, string? Active) ParsePlans(string output)
    {
        var plans = new List<(string, string)>(); string? active = null;
        foreach (var line in output.Split('\n'))
        {
            var m = PlanLine().Match(line);
            if (!m.Success) continue;
            var id = m.Groups[1].Value.ToLowerInvariant();
            if (!plans.Any(p => p.Item1 == id)) plans.Add((id, m.Groups[2].Value.Trim()));
            if (line.TrimEnd().EndsWith('*')) active ??= id;
        }
        return (plans, active);
    }

    /// <summary>The plan game mode turns on: Ultimate Performance, else High performance (by GUID or name).</summary>
    internal static string? FastestPlan(IReadOnlyList<(string Id, string Name)> plans)
    {
        const string high = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        return plans.FirstOrDefault(p => p.Id == ultimate || p.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase)).Id
            ?? plans.FirstOrDefault(p => p.Id == high || p.Name.Contains("High performance", StringComparison.OrdinalIgnoreCase)).Id;
    }

    public async Task<GameModeState> Toggle(CancellationToken ct)
    {
        var widget = Widget();
        if (widget is null) return _state with { Error = "Add the Game mode widget to an enabled page first" };
        await _gate.WaitAsync(ct);
        try
        {
            if (!OperatingSystem.IsWindows()) return _state = _state with { Error = "Game mode works on Windows" };
            var (plans, active) = ParsePlans(await Powercfg(["/list"], ct));
            if (!_state.Active)
            {
                var target = FastestPlan(plans);
                if (target is not null && target != active) await Powercfg(["/setactive", target], ct);
                var closed = new List<string>();
                foreach (var name in CloseList(widget.Str("close")))
                    foreach (var p in Process.GetProcessesByName(name))
                        using (p)
                        {
                            try { if (p.CloseMainWindow()) { if (!closed.Contains(name)) closed.Add(name); } }
                            catch (Exception ex) { log.LogDebug("game mode: close {Name}: {Msg}", name, ex.Message); }
                        }
                if (widget.Str("page") is { Length: > 0 } page) Goto(page);
                _state = new GameModeState(true, plans.FirstOrDefault(p => p.Id == target).Name, active, closed,
                    target is null ? "No High performance power plan on this computer" : null);
            }
            else
            {
                if (_state.PreviousPlan is { } previous && plans.Any(p => p.Id == previous)) await Powercfg(["/setactive", previous], ct);
                if (widget.Str("backPage") is { Length: > 0 } back) Goto(back);
                _state = new GameModeState(false, plans.FirstOrDefault(p => p.Id == _state.PreviousPlan).Name, null, [], null);
            }
            return _state;
        }
        finally { _gate.Release(); }
    }

    private void Goto(string page) => push.Emit("goto", JsonSerializer.SerializeToElement(new { page, countdown = 0 }));

    private static async Task<string> Powercfg(string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powercfg.exe");
        foreach (var a in args) psi.ArgumentList.Add(a);
        var result = await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(10), ct);
        return result.Output;
    }
}
