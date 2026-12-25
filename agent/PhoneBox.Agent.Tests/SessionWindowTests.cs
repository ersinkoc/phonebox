using Xunit;
using static PhoneBox.Agent.SessionWindow;

namespace PhoneBox.Agent.Tests;

/// <summary>Finding the window an AI session runs in, from its process (#1164).</summary>
public class SessionWindowTests
{
    private static readonly DateTime T = new(2026, 12, 25, 12, 0, 0);
    private static Dictionary<int, Proc> Procs(params (int Pid, int Parent, string Name, int Min)[] all) =>
        all.ToDictionary(p => p.Pid, p => new Proc(p.Parent, p.Name, p.Min < 0 ? null : T.AddMinutes(p.Min)));

    [Fact]
    public void TheTerminalAboveTheShellIsFound()
    {
        var procs = Procs((1, 0, "explorer", 0), (10, 1, "WindowsTerminal", 1), (11, 10, "pwsh", 2), (12, 11, "claude", 3));
        Assert.Equal(7, Find(12, "phonebox", procs, [new(5, 1, "Downloads"), new(7, 10, "pwsh")])!.Value.Handle);
    }

    [Fact]
    public void AnEditorsWindowIsTheOneWithTheProject()
    {
        var procs = Procs((1, 0, "explorer", 0), (10, 1, "Code", 1), (11, 10, "Code", 2), (12, 11, "claude", 3));
        Window[] windows = [new(5, 10, "a.js - other - Visual Studio Code"), new(6, 10, "main.js - PhoneBox - Visual Studio Code")];
        Assert.Equal(6, Find(12, "phonebox", procs, windows)!.Value.Handle);
        Assert.Equal(5, Find(12, "gone", procs, windows)!.Value.Handle); // none names it: the front one
        Assert.Equal(5, Find(12, "", procs, windows)!.Value.Handle);
        // a short name inside another word doesn't count
        Assert.Equal(4, Find(12, "ui", procs, [new(3, 10, "guide.md - docs"), new(4, 10, "app.ts - ui - Visual Studio Code")])!.Value.Handle);
        Assert.Equal(3, Find(12, "ui", procs, [new(3, 10, "guide.md - docs"), new(4, 10, "build")])!.Value.Handle);
    }

    [Fact]
    public void AFolderWindowIsNeverTaken()
    {
        var procs = Procs((1, 0, "explorer", 0), (11, 1, "cmd", 2), (12, 11, "claude", 3), (20, 1, "WindowsTerminal", 1));
        Assert.Null(Find(12, "phonebox", procs, [new(5, 1, "phonebox")]));
        // a console handed to the terminal: the terminal is not among the parents
        Assert.Equal(8, Find(12, "phonebox", procs, [new(5, 1, "phonebox"), new(8, 20, "Claude")])!.Value.Handle);
    }

    [Fact]
    public void AParentsNumberTakenByAYoungerProcessIsNotFollowed()
    {
        Window[] windows = [new(5, 11, "Notepad")];
        Assert.Null(Find(12, "", Procs((11, 1, "notepad", 9), (12, 11, "claude", 3)), windows));
        Assert.Equal(5, Find(12, "", Procs((11, 1, "admin-console", -1), (12, 11, "claude", 3)), windows)!.Value.Handle); // start time not told
    }

    [Fact]
    public void ALoopOrAGoneProcessEnds()
    {
        Assert.Null(Find(12, "", Procs((11, 12, "a", 1), (12, 11, "b", 1)), []));
        Assert.Null(Find(99, "", Procs((1, 1, "x", 1)), [new(5, 1, "x")]));
    }

    [Fact]
    public void OnlyAKnownSessionWithItsProcessAndTheSwitchOn()
    {
        AgentSession[] sessions = [new("claude:a", "claude", "A", "proj", "idle", null, 0, 0, Pid: 42), new("codex:b", "codex", "B", "b", "idle", null, 0, 0)];
        var asked = new List<(int, string)>();
        bool Bring(int pid, string project) { asked.Add((pid, project)); return true; }
        var cfg = new AgentConfig();
        Assert.NotNull(Show(cfg, sessions, "claude:a", Bring)); // off by default
        cfg.Display.SessionTap = true;
        Assert.Null(Show(cfg, sessions, "claude:a", Bring));
        Assert.NotNull(Show(cfg, sessions, "codex:b", Bring));
        Assert.NotNull(Show(cfg, sessions, "claude:zz", Bring));
        Assert.NotNull(Show(cfg, sessions, null, Bring));
        Assert.Equal([(42, "proj")], asked);
        Assert.NotNull(Show(cfg, sessions, "claude:a", (_, _) => false));
    }
}
