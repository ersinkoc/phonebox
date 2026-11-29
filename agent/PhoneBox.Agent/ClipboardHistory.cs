namespace PhoneBox.Agent;

public sealed record ClipItem(int Id, string Text, int Chars, long At);

/// <summary>
/// Clipboard history widget: the last 10 texts copied on this computer, kept in memory only (never written to disk) and
/// only while a Clipboard history widget is on an enabled page. A copy that Windows marks as private (password managers
/// set ExcludeClipboardContentFromMonitorProcessing, or CanIncludeInClipboardHistory = 0) is never taken. A tap on the
/// phone puts an item back on the clipboard, and optionally pastes it (Ctrl+V) into the window in front.
/// </summary>
public sealed class ClipboardHistory(ConfigStore config, ILogger<ClipboardHistory> log) : BackgroundService
{
    internal const int MaxItems = 10;
    internal const int MaxChars = 20_000;
    private readonly object _gate = new();
    private readonly List<ClipItem> _items = [];
    private int _nextId = 1;

    public bool Enabled => config.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == "clipboard");

    public IReadOnlyList<ClipItem> Snapshot()
    {
        lock (_gate) return _items.Select(i => i with { Text = i.Text.Length > 300 ? i.Text[..300] + "…" : i.Text }).ToList();
    }

    /// <summary>Adds a copy at the top; an equal text already in the list moves up instead of showing twice.</summary>
    internal static List<ClipItem> Add(List<ClipItem> items, string text, int id, long at)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) return items;
        var next = items.Where(i => i.Text != text).ToList();
        next.Insert(0, new ClipItem(id, text, text.Length, at));
        if (next.Count > MaxItems) next.RemoveRange(MaxItems, next.Count - MaxItems);
        return next;
    }

    internal void Remember(string text)
    {
        lock (_gate)
        {
            var next = Add(_items, text, _nextId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (ReferenceEquals(next, _items)) return;
            _nextId++;
            _items.Clear(); _items.AddRange(next);
        }
    }

    public void Clear() { lock (_gate) _items.Clear(); }

    /// <summary>Puts an item back on the clipboard (and pastes it); false when the item is gone.</summary>
    public bool Use(int id, bool paste)
    {
        string? text;
        lock (_gate) text = _items.FirstOrDefault(i => i.Id == id)?.Text;
        if (text is null) return false;
#if WINDOWS
        var ok = RunSta(() => System.Windows.Forms.Clipboard.SetText(text, System.Windows.Forms.TextDataFormat.UnicodeText));
        if (ok && paste) { Thread.Sleep(80); KeySender.SendKeys("Ctrl+V"); }
        return ok;
#else
        return false;
#endif
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
#if WINDOWS
        uint seen = 0;
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(500, ct);
            if (!Enabled) { if (seen != 0) { Clear(); seen = 0; } continue; }
            var seq = GetClipboardSequenceNumber();
            if (seq == seen) continue;
            var first = seen == 0;
            seen = seq;
            if (first) continue; // only what is copied while the widget is shown, not what was on the clipboard before
            string? text = null;
            RunSta(() => text = ReadAllowedText());
            if (text is not null) Remember(text);
        }
#else
        log.LogDebug("clipboard history: Windows only");
        await Task.CompletedTask;
#endif
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    private static string? ReadAllowedText()
    {
        var data = System.Windows.Forms.Clipboard.GetDataObject();
        if (data is null) return null;
        // the formats Windows defines for "do not keep this" (password managers, the clipboard history setting)
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return null;
        if (data.GetDataPresent("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms
            && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return null;
        return data.GetDataPresent(System.Windows.Forms.DataFormats.UnicodeText)
            ? data.GetData(System.Windows.Forms.DataFormats.UnicodeText) as string : null;
    }

    /// <summary>The clipboard is reached from a single-threaded apartment; busy (another app holds it) gives false.</summary>
    private bool RunSta(Action action)
    {
        var ok = false;
        var thread = new Thread(() =>
        {
            for (int attempt = 0; attempt < 3 && !ok; attempt++)
            {
                try { action(); ok = true; }
                catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(60); }
                catch (Exception ex) { log.LogDebug("clipboard: {Msg}", ex.Message); return; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(2000);
        return ok;
    }
#endif
}
