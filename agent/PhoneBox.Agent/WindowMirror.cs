using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// Window mirror widget: a view-only picture of one window on this computer (VS Code, Cursor, Claude, Visual Studio…),
/// picked in the widget by its program or title. Each picture is taken when the panel asks for it (a few times a second
/// while the widget is on screen, nothing otherwise), with PrintWindow so a window behind others still shows, scaled down
/// to the size the widget asks for, as a JPEG. Only a widget on an enabled page can be asked; the picture goes to the
/// paired phone only (the same link as every other widget).
/// </summary>
public sealed class WindowMirror(ConfigStore config)
{
    internal const int MaxWidth = 1600;

    private WidgetConfig? Widget(string id) =>
        config.Get().Widgets(enabledPagesOnly: true).FirstOrDefault(w => w.Type == "window-mirror" && w.Id == id);

    /// <summary>The widget's "window" option split into words to match: "Code" or "code, cursor" (program or title).</summary>
    internal static string[] Terms(string? option) =>
        (option ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t[..^4] : t).Where(t => t.Length > 0).Take(5).ToArray();

    /// <summary>Whether a window matches: its program name equals a term, or its title contains one.</summary>
    internal static bool Matches(string process, string title, IReadOnlyList<string> terms) =>
        terms.Any(t => process.Equals(t, StringComparison.OrdinalIgnoreCase) || title.Contains(t, StringComparison.OrdinalIgnoreCase));

    /// <summary>The picture's size for a widget <paramref name="boxWidth"/> wide (its pixels), keeping the window's shape.</summary>
    internal static (int W, int H) ScaledSize(int windowW, int windowH, int boxWidth)
    {
        var w = Math.Clamp(boxWidth, 160, MaxWidth);
        if (windowW <= w) return (windowW, windowH);
        return (w, Math.Max(1, (int)Math.Round((double)windowH * w / windowW)));
    }

    /// <summary>A JPEG of the widget's window, or an error text ("Window not found", …).</summary>
    public (byte[]? Jpeg, string? Error) Capture(string widgetId, int width)
    {
        var w = Widget(widgetId);
        if (w is null) return (null, "Add the Window mirror widget to an enabled page");
        var terms = Terms(w.Str("window"));
        if (terms.Length == 0) return (null, "Choose a window in the widget's settings");
#if WINDOWS
        var hwnd = Find(terms);
        if (hwnd == IntPtr.Zero) return (null, "Window not found: " + string.Join(", ", terms));
        if (IsIconic(hwnd)) return (null, "The window is minimised: restore it on the computer, or tap here");
        return Grab(hwnd, width, Math.Clamp(w.Int("quality") ?? 70, 30, 90));
#else
        return (null, "Window mirror works on Windows");
#endif
    }

    /// <summary>Brings the widget's window to the front on this computer.</summary>
    public bool Focus(string widgetId)
    {
        var w = Widget(widgetId);
        if (w is null) return false;
#if WINDOWS
        var hwnd = Find(Terms(w.Str("window")));
        if (hwnd == IntPtr.Zero) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
        return SetForegroundWindow(hwnd);
#else
        return false;
#endif
    }

#if WINDOWS
    /// <summary>The largest visible top-level window that matches.</summary>
    private static IntPtr Find(string[] terms)
    {
        IntPtr best = IntPtr.Zero; long bestArea = 0;
        var names = new Dictionary<uint, string>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            var len = GetWindowTextLength(h);
            if (len == 0) return true;
            var sb = new System.Text.StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            GetWindowThreadProcessId(h, out var pid);
            if (!names.TryGetValue(pid, out var process))
            {
                try { using var p = Process.GetProcessById((int)pid); process = p.ProcessName; } catch { process = ""; }
                names[pid] = process;
            }
            if (!Matches(process, sb.ToString(), terms)) return true;
            if (!GetWindowRect(h, out var r)) return true;
            long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
            if (area > bestArea) { bestArea = area; best = h; }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    private static (byte[]? Jpeg, string? Error) Grab(IntPtr hwnd, int width, int quality)
    {
        if (!GetWindowRect(hwnd, out var r)) return (null, "Window not found");
        int ww = r.Right - r.Left, wh = r.Bottom - r.Top;
        if (ww <= 0 || wh <= 0) return (null, "Window not found");
        using var full = new System.Drawing.Bitmap(ww, wh, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(full))
        {
            var hdc = g.GetHdc();
            try
            {
                // PW_RENDERFULLCONTENT (2): GPU-drawn windows (browsers, Electron apps such as VS Code) come out whole
                if (!PrintWindow(hwnd, hdc, 2)) return (null, "The window could not be captured");
            }
            finally { g.ReleaseHdc(hdc); }
        }
        var (sw, sh) = ScaledSize(ww, wh, width);
        using var scaled = new System.Drawing.Bitmap(sw, sh);
        using (var g = System.Drawing.Graphics.FromImage(scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(full, 0, 0, sw, sh);
        }
        var codec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using var args = new System.Drawing.Imaging.EncoderParameters(1);
        args.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
        using var ms = new MemoryStream();
        scaled.Save(ms, codec, args);
        return (ms.ToArray(), null);
    }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
#endif
}
