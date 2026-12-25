using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// The window an AI session runs in, brought to the front from a tap on its message on the phone (#1164). The phone names
/// the session only. From the session's own process the parents are followed up to the first one with a window: the
/// terminal, or the editor of an extension session. An editor has one process for all its windows, so the one whose title
/// names the session's project is taken.
/// </summary>
internal static class SessionWindow
{
    internal readonly record struct Proc(int Parent, string Name, DateTime? Started);
    internal readonly record struct Window(nint Handle, int Pid, string Title);

    private const string Terminal = "WindowsTerminal";

    /// <param name="windows">The windows on the desktop, front to back.</param>
    internal static Window? Find(int pid, string project, IReadOnlyDictionary<int, Proc> procs, IReadOnlyList<Window> windows)
    {
        for (var step = 0; step < 16 && procs.TryGetValue(pid, out var p); step++)
        {
            // the desktop's own process has folder windows; it started the terminal and is none itself
            if (p.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) break;
            if (Pick(windows.Where(w => w.Pid == pid).ToList(), project) is { } own) return own;
            // a parent that is gone may have left its number to a younger process, which is not the parent
            if (!procs.TryGetValue(p.Parent, out var parent) || p.Parent == pid || parent.Started > p.Started) break;
            pid = p.Parent;
        }
        // a console opened outside the terminal is handed to it, with no parent between them
        return Pick(windows.Where(w => procs.TryGetValue(w.Pid, out var p) && p.Name.Equals(Terminal, StringComparison.OrdinalIgnoreCase)).ToList(), project);
    }

    private static Window? Pick(List<Window> windows, string project) => windows.Count == 0 ? null
        : project.Length > 0 && windows.FindIndex(w => Names(w.Title, project)) is >= 0 and var named ? windows[named]
        : windows[0];

    /// <summary>The project as a word of its own: "ui" is not in "guide.md".</summary>
    private static bool Names(string title, string project)
    {
        for (var at = 0; (at = title.IndexOf(project, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
            if ((at == 0 || !char.IsLetterOrDigit(title[at - 1]))
                && (at + project.Length == title.Length || !char.IsLetterOrDigit(title[at + project.Length]))) return true;
        return false;
    }

    /// <summary>An error for the phone, or null when the window came to the front.</summary>
    internal static string? Show(AgentConfig cfg, IReadOnlyList<AgentSession> sessions, string? id, Func<int, string, bool>? bring = null)
    {
        if (!cfg.Display.SessionTap) return "Bringing a session's window to the front is off in Settings › Display";
        if (sessions.FirstOrDefault(s => s.Id == id) is not { } session) return "That session is no longer in the list";
        return session.Pid is { } pid && (bring ?? Bring)(pid, session.Project) ? null : "Its window was not found";
    }

#if WINDOWS
    private static bool Bring(int pid, string project) =>
        Find(pid, project, Processes(), Windows()) is { } window && WindowsDeckNative.FocusWindow(window.Handle);

    internal static Dictionary<int, Proc> Processes()
    {
        var all = new Dictionary<int, Proc>();
        var snap = CreateToolhelp32Snapshot(2 /* processes */, 0);
        if (snap == -1) return all;
        try
        {
            var e = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (var more = Process32FirstW(snap, ref e); more; more = Process32NextW(snap, ref e))
                all[e.Pid] = new Proc(e.Parent, Path.GetFileNameWithoutExtension(e.Exe), Started(e.Pid));
        }
        finally { CloseHandle(snap); }
        return all;
    }

    // null for a process of another user or an elevated one, which is then taken at its word
    private static DateTime? Started(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.StartTime; }
        catch { return null; }
    }

    /// <summary>The visible windows with a title that no other window owns, front to back.</summary>
    internal static List<Window> Windows()
    {
        var all = new List<Window>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /* owner */) != 0) return true;
            var title = new StringBuilder(512);
            if (GetWindowTextW(h, title, title.Capacity) == 0) return true;
            GetWindowThreadProcessId(h, out var pid);
            all.Add(new Window(h, pid, title.ToString()));
            return true;
        }, 0);
        return all;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Pid;
        public nint Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
    }
    private delegate bool Each(nint window, nint arg);
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint snap, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint snap, ref Entry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint arg);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
#else
    private static bool Bring(int pid, string project) => false;
#endif
}
